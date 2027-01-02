using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using ManagedBass;
using ManagedBass.Mix;
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
using ManagedBass.Wasapi;
using ManagedBass.Asio;
#endif

namespace OurTaiko
{
    /// <summary>
    /// One BASS output for the application. Scene AudioSources only keep their authored clip/volume;
    /// all playback goes through AudioBus. When no device opens, BASS's "No Sound" device keeps
    /// streams and positions running silently.
    /// </summary>
    public sealed class AudioEngine : MonoBehaviour
    {
        public static AudioEngine Instance { get; private set; }
        public AudioBackend Backend { get; private set; } = AudioBackend.BassSimple;
        public string Diagnostics { get; private set; }
        /// <summary>The ALSA card BassSimple holds exclusively; null on the shared output.</summary>
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
        public string ExclusiveDevice => linuxDevice?.Name;
        /// <summary>Why the ALSA card that was asked for is not the one playing; null otherwise.</summary>
        public string ExclusiveFailure => linuxDevice == null && appliedOptions != null
            && appliedOptions.UsesLinuxAlsa(SoundSettings.Platform) ? Failure : null;
#else
        public string ExclusiveDevice => null;
        public string ExclusiveFailure => null;
#endif
        /// <summary>Why the requested output could not open; null while it plays through a device.</summary>
        public string Failure { get; private set; }
        public bool Silent { get; private set; }
        /// <summary>False only when the BASS library itself cannot initialize; playback calls then do nothing.</summary>
        public bool Available { get; private set; }
        /// <summary>Test seam: makes every device fail so the silent output is exercised without hardware.</summary>
        public static bool SimulateDeviceFailure { get; set; }
        public int Mixer { get; private set; }
        /// <summary>
        /// Seconds between handing a sound to the output and hearing it, as the output reports it: BASS_INFO
        /// latency (BassSimple; 0 on the silent device), the WASAPI buffer, the ASIO output latency.
        /// Tests set it, so the look-ahead runs without a device.
        /// </summary>
        public double OutputLatency { get; set; }
        /// <summary>The clock setting (AudioOptions.clock) for this output; read live.</summary>
        public ClockTiming Timing => new ClockTiming(SettingManager.EnsureInstance().Settings.audio.HeardClock(Backend), Backend, OutputLatency);
        /// <summary>
        /// How long what the game's mixer hands the device now takes to be heard, asked of the device as
        /// it stands (MajdataPlay's GetOutputLatencySeconds): the data WASAPI has queued, ASIO's latency.
        /// 0 where the output has no mixer of the game's, and where the device cannot say.
        /// </summary>
        public double MixerDelay
        {
            get
            {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
                if (asioInitialized)
                {
                    double rate = BassAsio.Rate;
                    int samples = BassAsio.GetLatency(false);
                    return samples > 0 && rate > 0 ? samples / rate : 0;
                }
                if (wasapiInitialized)
                {
                    int queued = BassWasapi.GetData(IntPtr.Zero, (int)DataFlags.Available);
                    if (queued <= 0 || !BassWasapi.GetInfo(out var info)) return 0;
                    double bytesPerSecond = (double)info.Frequency * info.Channels * sizeof(float);
                    return bytesPerSecond > 0 ? queued / bytesPerSecond : 0;
                }
#endif
                return 0;
            }
        }
        public float[,] MixingMatrix { get; private set; }
        AudioOptions appliedOptions;
        public bool HasPendingDeviceChanges => appliedOptions != null && !appliedOptions.SameDeviceSettings(SettingManager.EnsureInstance().Settings.audio);
        /// <summary>Held while the output is opened or closed, and by native sample preparation.</summary>
        internal static readonly object DeviceLock = new object();
        /// <summary>Goes up each time the output is closed; a sample or decode of an earlier generation is stale.</summary>
        public int Generation { get; private set; }
        bool applying;
        bool initialized;
        bool nativeInitialized;
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
        LinuxAudioReservation linuxReservation;
        LinuxAudioDevice linuxDevice;
        /// <summary>Set once the ALSA manager has let go of a card: the shared output may need a moment to return.</summary>
        bool linuxRecoveryPending;
        /// <summary>BASS's current device is per thread; an output opened off the main thread is selected here again.</summary>
        int openedDevice = -1;
#endif
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        bool wasapiInitialized, asioInitialized;
#endif
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap() => EnsureInstance();
        public static AudioEngine EnsureInstance()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<AudioEngine>();
            if (existing != null) { existing.Initialize(); return existing; }
            return new GameObject(nameof(AudioEngine)).AddComponent<AudioEngine>();
        }
        void Awake() => Initialize();
        void Initialize()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            if (initialized) return;
            initialized = true;
            DontDestroyOnLoad(gameObject);
            appliedOptions = SettingManager.EnsureInstance().Settings.Clone().audio;
            InitializeOutput(appliedOptions, true);
        }
        /// <summary>
        /// Opens the output the options ask for. With `allowFallback` a failure falls back to BassSimple's
        /// default device, then to the silent one, and is kept in Failure; without it the failure is thrown.
        /// </summary>
        void InitializeOutput(AudioOptions options, bool allowFallback)
        {
            Backend = AudioBackend.BassSimple; Failure = null; Silent = false; Available = false; OutputLatency = 0;
            var backend = options.Backend;
            try
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                Bass.Configure(Configuration.AndroidAAudio, options.androidAAudio);
#endif
                Bass.Configure(Configuration.UpdatePeriod, Math.Clamp(options.updatePeriodMs, 5, 100));
                Bass.Configure(Configuration.PlaybackBufferLength, Math.Clamp(options.playbackBufferMs, Math.Clamp(options.updatePeriodMs, 5, 100) + 1, 5000));
                Bass.Configure(Configuration.DevicePeriod, options.Period(SoundSettings.Platform));
                Bass.Configure(Configuration.DeviceBufferLength, options.Buffer(SoundSettings.Platform));
                Bass.Configure(Configuration.DevNonStop, true);
            }
            catch (Exception error)
            {
                // DllNotFoundException and friends: there is no BASS at all.
                if (!allowFallback) throw;
                Failure = error.Message;
                Diagnostics = "No audio output: " + Failure;
                Log.Error("Audio", Diagnostics);
                return;
            }
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
            if (options.UsesLinuxAlsa(SoundSettings.Platform))
            {
                try { InitLinuxAlsa(options); }
                catch (Exception error)
                {
                    FreeNative();
                    if (!allowFallback) throw;
                    Failure = error.Message;
                }
            }
#endif
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            if (backend != AudioBackend.BassSimple)
            {
                try
                {
                    if (backend == AudioBackend.BassASIO) InitAsio(options);
                    else InitWasapi(options);
                }
                catch (Exception error)
                {
                    FreeNative();
                    if (!allowFallback && backend != AudioBackend.Automatic) throw;
                    Failure = error.Message;
                }
            }
#else
            if (!allowFallback && (backend == AudioBackend.BassWASAPI || backend == AudioBackend.BassASIO))
                throw new PlatformNotSupportedException("This audio backend requires Windows");
#endif
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
            if (Mixer == 0 && !Available)
            {
                try { InitSharedBass(options); }
#else
            if (Mixer == 0)
            {
                try { InitBass(options, -1); }
#endif
                catch (Exception error)
                {
                    FreeNative();
                    if (!allowFallback) throw;
                    Failure = Failure == null ? error.Message : Failure + "; " + error.Message;
                    try { InitBass(options, Bass.NoSoundDevice); Silent = true; }
                    catch (Exception silent)
                    {
                        FreeNative();
                        Failure += "; " + silent.Message;
                    }
                }
            }
            if (!Available)
            {
                Diagnostics = "No audio output: " + Failure;
                Log.Error("Audio", Diagnostics);
                return;
            }
            string device = Silent ? "" : Backend == AudioBackend.BassSimple && Bass.GetDeviceInfo(Bass.CurrentDevice, out var actualDevice) ? actualDevice.Name + " (" + actualDevice.Driver + ")" : "native output";
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
            if (linuxDevice != null) device = linuxDevice.Name + " (" + linuxDevice.Driver + ", ALSA exclusive)";
#endif
            Diagnostics = (Silent ? "Silent (no device)" : Backend.ToString()) + "; " + device + $"; {options.Rate} Hz requested; device period {options.Period(SoundSettings.Platform)} ms requested; buffer {options.Buffer(SoundSettings.Platform)} ms requested; stream buffering disabled; reported output latency {OutputLatency * 1000:0.0} ms (not end-to-end)";
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
            if (linuxDevice != null) Diagnostics += "; " + linuxDevice.HardwareParameters();
#endif
            if (Failure != null) Diagnostics += "; fallback: " + Failure;
            if (Silent) Log.Warn("Audio", Diagnostics);
            else Log.Info("Audio", Diagnostics);
        }
        static void Check(bool success, string operation)
        {
            if (!success) throw new InvalidOperationException(operation + ": " + Bass.LastError);
        }
        void InitBass(AudioOptions options, int device)
        {
            if (SimulateDeviceFailure && device != Bass.NoSoundDevice) throw new InvalidOperationException("BASS device initialization: simulated failure");
            Check(Bass.Init(device, options.Rate), "BASS device initialization");
            nativeInitialized = true;
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
            openedDevice = Bass.CurrentDevice;
#endif
            OutputLatency = device == Bass.NoSoundDevice ? 0 : Math.Max(0, Bass.Info.Latency) / 1000.0;
            Backend = AudioBackend.BassSimple;
            Available = true;
        }
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
        void InitLinuxAlsa(AudioOptions options)
        {
            var devices = LinuxAudioDevices.Enumerate(out string enumerationFailure);
            var device = LinuxAudioDevices.Resolve(devices, options.linuxAlsaDevice);
            if (device == null) throw new InvalidOperationException("Selected ALSA hardware device is missing or not selected; "
                + (enumerationFailure ?? "select an available output"));
            if (SimulateDeviceFailure) throw new InvalidOperationException("ALSA initialization: simulated failure");
            device.CheckUnmanagedUsers();
            linuxReservation = new LinuxAudioReservation(device.Card, ref linuxRecoveryPending);
            // ReserveDevice1's response precedes PipeWire's asynchronous PCM close. Only retry
            // transient busy/driver errors, with a bounded deadline; never steal an active client.
            var waiting = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                try { InitBass(options, device.BassIndex); }
                catch (InvalidOperationException) when (!nativeInitialized && waiting.ElapsedMilliseconds < 1000
                    && (Bass.LastError == Errors.Busy || Bass.LastError == Errors.Driver))
                {
                    Thread.Sleep(10);
                    continue;
                }
                if ((Bass.Info.InitFlags & DeviceInitFlags.DMix) == 0) break;
                // A failed direct open can race the manager's close: BASS's automatic dmix
                // retry may succeed a moment later. Close it and retry direct hardware instead.
                Check(Bass.Free(), "Close shared ALSA retry");
                nativeInitialized = false;
                Available = false;
                OutputLatency = 0;
                if (waiting.ElapsedMilliseconds >= 1000)
                    throw new InvalidOperationException("ALSA hardware was unavailable; BASS tried shared dmix output");
                Thread.Sleep(10);
            }
            linuxDevice = device;
        }
        void InitSharedBass(AudioOptions options)
        {
            var waiting = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                while (true)
                {
                    try { InitBass(options, -1); return; }
                    // After closing our reservation, the manager must rebuild the shared sink.
                    // Its D-Bus ownership alone does not mean that the sink is ready yet.
                    catch (InvalidOperationException) when (linuxRecoveryPending && !SimulateDeviceFailure
                        && !nativeInitialized && waiting.ElapsedMilliseconds < 2000
                        && (Bass.LastError == Errors.Busy || Bass.LastError == Errors.Driver || Bass.LastError == Errors.Unknown))
                    {
                        Thread.Sleep(10);
                    }
                }
            }
            finally { linuxRecoveryPending = false; }
        }
#endif
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        void InitWasapi(AudioOptions options)
        {
            if (SimulateDeviceFailure) throw new InvalidOperationException("WASAPI initialization: simulated failure");
            Check(Bass.Init(Bass.NoSoundDevice, options.Rate), "BASS decode device");
            nativeInitialized = true;
            var combinations = new[] { (true, true), (true, false), (false, true), (false, false) };
            bool attempt = false;
            foreach (var pair in combinations)
            {
                if (pair == (options.wasapiExclusive, options.wasapiRaw)) attempt = true;
                if (!attempt) continue;
                var flags = WasapiInitFlags.EventDriven;
                if (pair.Item1) flags |= WasapiInitFlags.Exclusive | (options.wasapiAsync ? WasapiInitFlags.Async : 0);
                if (pair.Item2) flags |= WasapiInitFlags.Raw;
                Mixer = OpenWasapi(flags,
                    pair.Item1 ? Mathf.Clamp(options.wasapiBufferSeconds, 0.005f, 0.5f) : 0,
                    !pair.Item1 && options.wasapiPeriodSeconds > 0 ? Mathf.Clamp(options.wasapiPeriodSeconds, 0.001f, 0.1f) : 0);
                if (Mixer != 0)
                {
                    wasapiInitialized = true;
                    break;
                }
            }
            if (!wasapiInitialized) throw new InvalidOperationException("WASAPI exclusive/shared initialization failed");
            Check(BassWasapi.GetInfo(out var info), "WASAPI format");
            // The mixer feeds the device 32-bit float; the buffer length is in bytes.
            double bytesPerSecond = (double)info.Frequency * info.Channels * sizeof(float);
            OutputLatency = bytesPerSecond > 0 ? Math.Max(0, info.BufferLength) / bytesPerSecond : 0;
            MixingMatrix = CreateMixingMatrix(Bass.ChannelGetInfo(Mixer).Channels);
            Check(BassWasapi.Start(), "Start WASAPI");
            Backend = AudioBackend.BassWASAPI;
            Available = true;
        }
        /// <summary>
        /// Opens the default WASAPI device in one mode and returns the mixer that feeds it, 0 when the mode is
        /// unavailable. BASSWASAPI reads the mixer itself (WasapiProc_Bass): a managed callback would register
        /// the output thread with the runtime, whose garbage collections suspend every registered thread, so a
        /// blocking collection (a scene load) would starve the device. Fed this way the device plays in the
        /// mixer's format and needs the mixer at initialization, so the format this mode selects is read first
        /// from a push-mode initialization that is freed again. Push mode rejects EventDriven, which does not
        /// change the format.
        /// </summary>
        static int OpenWasapi(WasapiInitFlags flags, float buffer, float period)
        {
            bool probed = BassWasapi.InitEx(BassWasapi.DefaultDevice, 0, 0, flags & ~WasapiInitFlags.EventDriven, buffer, period, BassWasapi.WasapiProc_Push);
            bool known = probed & BassWasapi.GetInfo(out var format);
            BassWasapi.Free();
            if (!known) return 0;
            int mixer = BassMix.CreateMixerStream(format.Frequency, format.Channels, BassFlags.Float | BassFlags.Decode | BassFlags.MixerNonStop);
            if (mixer == 0) return 0;
            Bass.ChannelSetAttribute(mixer, ChannelAttribute.Buffer, 0);
            Bass.ChannelSetAttribute(mixer, (ChannelAttribute)86017, 8);
            if (BassWasapi.InitEx(BassWasapi.DefaultDevice, format.Frequency, format.Channels, flags, buffer, period, BassWasapi.WasapiProc_Bass, (IntPtr)mixer))
                return mixer;
            BassWasapi.Free();
            Bass.StreamFree(mixer);
            return 0;
        }
        void InitAsio(AudioOptions options)
        {
            if (SimulateDeviceFailure) throw new InvalidOperationException("ASIO initialization: simulated failure");
            Check(Bass.Init(Bass.NoSoundDevice, options.Rate), "BASS decode device");
            nativeInitialized = true;
            if (!BassAsio.Init(options.asioDevice, AsioInitFlags.Thread)) throw new InvalidOperationException("ASIO initialization: " + BassAsio.LastError);
            asioInitialized = true;
            BassAsio.Rate = options.Rate;
            Mixer = BassMix.CreateMixerStream((int)BassAsio.Rate, BassAsio.Info.Outputs, BassFlags.Float | BassFlags.Decode | BassFlags.MixerNonStop);
            Check(Mixer != 0, "ASIO mixer");
            Bass.ChannelSetAttribute(Mixer, ChannelAttribute.Buffer, 0);
            Bass.ChannelSetAttribute(Mixer, (ChannelAttribute)86017, 8);
            MixingMatrix = CreateMixingMatrix(Bass.ChannelGetInfo(Mixer).Channels);
            BassAsio.ChannelEnableBass(false, 0, Mixer, true);
            BassAsio.ChannelSetFormat(false, 0, AsioSampleFormat.Float);
            BassAsio.ChannelJoin(false, 1, 0);
            BassAsio.ChannelSetFormat(false, 1, AsioSampleFormat.Float);
            if (!BassAsio.Start(Math.Max(0, options.asioBufferSamples)))
                throw new InvalidOperationException("ASIO stereo output: " + BassAsio.LastError);
            double asioRate = BassAsio.Rate;
            OutputLatency = asioRate > 0 ? Math.Max(0, BassAsio.GetLatency(false)) / asioRate : 0;
            Backend = AudioBackend.BassASIO;
            Available = true;
        }
#endif
        /// <summary>
        /// Reopens the output with the device settings that changed; when that fails, restores the last
        /// usable ones (in the saved settings too) and throws. Called under the settings scene's closed
        /// transition, before the next scene loads. Native preparation holds the same lock; wait without
        /// blocking the main thread.
        /// </summary>
        public async Task ApplyPendingSettingsAsync()
        {
            if (!HasPendingDeviceChanges) return;
            if (applying) throw new InvalidOperationException("Audio settings are already being applied");
            applying = true;
            bool entered = false;
            try
            {
                while (!(entered = Monitor.TryEnter(DeviceLock)))
                    await Awaitable.NextFrameAsync(destroyCancellationToken);
                var manager = SettingManager.EnsureInstance();
                var requested = manager.Settings.Clone().audio;
                var previous = appliedOptions;
                Generation++;
                foreach (var bus in FindObjectsByType<AudioBus>(FindObjectsInactive.Include))
                { bus.Stop(); bus.Release(); }
                NativeAudioSample.ReleaseAll();
                FreeNative();
                Exception error = null;
                void Reopen()
                {
                    try { InitializeOutput(requested, false); }
                    catch (Exception failure)
                    {
                        error = failure;
                        FreeNative();
                        InitializeOutput(previous, true);
                    }
                }
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
                // Opening ALSA hardware waits on the reservation manager and on the card (seconds
                // at worst). Do it on a worker: Available is false meanwhile, so preparation that
                // takes the lock first is cancelled, and anything after it waits for the new output.
                Monitor.Exit(DeviceLock);
                entered = false;
                await Task.Run(() => { lock (DeviceLock) Reopen(); });
                if (nativeInitialized && openedDevice >= 0) Bass.CurrentDevice = openedDevice;
#else
                Reopen();
#endif
                if (error == null) appliedOptions = requested;
                else
                {
                    // Keep live volume changes while restoring the last usable device configuration.
                    var restored = manager.Settings.Clone();
                    previous.volume = restored.audio.volume;
                    previous.balanceLoudness = restored.audio.balanceLoudness;
                    restored.audio = previous;
                    manager.Set(restored);
                    throw new InvalidOperationException("Could not apply audio settings; restored " + Backend + ": " + error.Message, error);
                }
            }
            finally
            {
                if (entered) Monitor.Exit(DeviceLock);
                applying = false;
            }
        }
        /// <summary>
        /// The matrix that spreads a stereo source over a mixer's output channels: left to the even
        /// ones, right to the odd ones. A single channel takes half of each, as does the middle of three.
        /// </summary>
        public static float[,] CreateMixingMatrix(int channels)
        {
            var matrix = new float[channels, 2];
            if (channels == 1) { matrix[0, 0] = matrix[0, 1] = 0.5f; return matrix; }
            for (int row = 0; row < channels; row++) matrix[row, row % 2] = 1;
            if (channels == 3) { matrix[1, 0] = matrix[1, 1] = 0.5f; matrix[2, 0] = 0; matrix[2, 1] = 1; }
            return matrix;
        }
        void OnApplicationPause(bool paused)
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            if (!Available) return;
            Bass.GlobalMusicVolume = paused ? 0 : 10000;
            Bass.GlobalSampleVolume = paused ? 0 : 10000;
            Bass.GlobalStreamVolume = paused ? 0 : 10000;
#endif
        }
        void FreeNative()
        {
            Available = false;
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            if (wasapiInitialized) { BassWasapi.Stop(); BassWasapi.Free(); wasapiInitialized = false; }
            if (asioInitialized) { BassAsio.Stop(); BassAsio.Free(); asioInitialized = false; }
#endif
            if (Mixer != 0) { Bass.StreamFree(Mixer); Mixer = 0; }
#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
            try
            {
                if (nativeInitialized) { Bass.Free(); nativeInitialized = false; }
            }
            finally
            {
                linuxDevice = null;
                openedDevice = -1;
                if (linuxReservation != null) linuxRecoveryPending = true;
                linuxReservation?.Dispose();
                linuxReservation = null;
            }
#else
            if (nativeInitialized) { Bass.Free(); nativeInitialized = false; }
#endif
        }
        void OnDestroy()
        {
            if (Instance != this) return;
            // Release pinned stream memory before unloading the native device, including Play-mode exit.
            foreach (var bus in FindObjectsByType<AudioBus>(FindObjectsInactive.Include)) bus.Release();
            lock (DeviceLock)
            {
                Generation++;
                NativeAudioSample.ReleaseAll();
                FreeNative();
            }
            Instance = null;
        }
    }
}
