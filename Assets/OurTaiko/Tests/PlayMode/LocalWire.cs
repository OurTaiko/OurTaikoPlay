using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The line between one game and the server: it counts the connections made over it, and can be cut, for a moment
    /// or for longer.
    /// </summary>
    public sealed class LocalWire : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Uri server;
        readonly List<TcpClient> ends = new List<TcpClient>();
        int opened;
        volatile bool isDown;

        public LocalWire(string server)
        {
            this.server = new Uri(server);
            listener.Start();
            _ = Task.Run(AcceptAsync);
        }

        public string Url => "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
        /// <summary>How many connections there were.</summary>
        public int Opened => Volatile.Read(ref opened);

        async Task AcceptAsync()
        {
            while (true)
            {
                TcpClient near;
                try { near = await listener.AcceptTcpClientAsync(); }
                catch (Exception) { return; /* Disposed. */ }
                if (isDown) { near.Close(); continue; }
                var far = new TcpClient();
                lock (ends) { ends.Add(near); ends.Add(far); }
                Interlocked.Increment(ref opened);
                near.NoDelay = far.NoDelay = true;
                try { await far.ConnectAsync(server.Host, server.Port); }
                catch (SocketException) { near.Close(); continue; /* The server is not there. */ }
                _ = CarryAsync(near, far);
                _ = CarryAsync(far, near);
            }
        }

        static async Task CarryAsync(TcpClient from, TcpClient to)
        {
            try { await from.GetStream().CopyToAsync(to.GetStream()); }
            catch (Exception) { /* Cut, or closed at the other end. */ }
            from.Close();
            to.Close();
        }

        /// <summary>While it is, the connections are gone and none can be made.</summary>
        public bool IsDown
        {
            get => isDown;
            set { isDown = value; if (value) Cut(); }
        }

        public void Cut()
        {
            lock (ends)
            {
                foreach (var end in ends) end.Close();
                ends.Clear();
            }
        }

        public void Dispose() { listener.Stop(); Cut(); }
    }
}
