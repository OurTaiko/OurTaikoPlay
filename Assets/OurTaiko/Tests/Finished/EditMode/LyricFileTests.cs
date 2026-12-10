using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace OurTaiko.Tests
{
    /// <summary>The lyric formats LYRICS names (LyricFile): LRC with word times, SRT, WebVTT and ASS/SSA.</summary>
    public sealed class LyricFileTests
    {
        static LyricTrack Read(string text, string extension) => LyricFile.Read(text, extension);

        static string Words(LyricLine line) => line.Text;

        [Test]
        public void LrcLinesLastUntilTheNextAndAnEmptyLineEndsOne()
        {
            var track = Read("[ti:Song]\n[ar:Someone]\n[00:01.50]one\n[00:03.00]two\n[00:05.123]\n[00:06]three\n", ".lrc");
            Assert.That(track.Lines.Select(Words), Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(track.Lines[0].Start, Is.EqualTo(1.5).Within(1e-9));
            Assert.That(track.Lines[0].End, Is.EqualTo(3).Within(1e-9));
            Assert.That(track.Lines[1].End, Is.EqualTo(5.123).Within(1e-9), "the empty line ends it");
            Assert.That(track.Lines[2].Start, Is.EqualTo(6));
            Assert.That(double.IsPositiveInfinity(track.Lines[2].End), Is.True, "the last line stays");
            Assert.That(track.Lines[0].Spans.Single().Karaoke, Is.EqualTo(KaraokeKind.None));
            // The default look: bottom centre of 1920 × 1080.
            Assert.That((track.Width, track.Height), Is.EqualTo((1920f, 1080f)));
            Assert.That(track.Lines[0].Alignment, Is.EqualTo(2));
        }

        [Test]
        public void LrcRepeatedTimesAndOffset()
        {
            // [offset:+500] shows the lyrics half a second earlier.
            var track = Read("[offset:+500]\n[00:10.00][00:02.00]chorus\n[00:04.00]verse\n", ".lrc");
            Assert.That(track.Lines.Select(l => (l.Start, Words(l))), Is.EqualTo(new[] { (1.5, "chorus"), (3.5, "verse"), (9.5, "chorus") }));
            Assert.That(track.Lines[0].End, Is.EqualTo(3.5).Within(1e-9));
        }

        [Test]
        public void EnhancedLrcWordTimesSweepEachWord()
        {
            var track = Read("[00:10.00]<00:10.00>Hel<00:10.50>lo <00:11.00>world<00:12.00>\n[00:13.00]next\n", ".lrc");
            var spans = track.Lines[0].Spans;
            Assert.That(spans.Select(s => s.Text), Is.EqualTo(new[] { "Hel", "lo ", "world" }));
            Assert.That(spans.All(s => s.Karaoke == KaraokeKind.Sweep), Is.True);
            Assert.That(spans.Select(s => (s.KaraokeStart, s.KaraokeEnd)), Is.EqualTo(new[] { (0.0, 0.5), (0.5, 1.0), (1.0, 2.0) }));
            // Inline [mm:ss.xx] times a word too; a repeat keeps the words' places in it.
            track = Read("[00:01.00][00:05.00]a[00:01.50]b\n", ".lrc");
            Assert.That(track.Lines.Select(l => l.Spans.Select(s => (s.Text, s.KaraokeStart)).ToArray()),
                Is.EqualTo(new[] { new[] { ("a", 0.0), ("b", 0.5) }, new[] { ("a", 0.0), ("b", 0.5) } }));
        }

        [Test]
        public void SrtCuesWithTheirTags()
        {
            var track = Read("1\n00:00:01,000 --> 00:00:04,500\nFirst <i>line</i>\nsecond row\n\n2\n00:00:05,000 --> 00:00:06,000\n{\\an8}<font color=\"#FF0000\">red</font> &amp; plain\n", ".srt");
            Assert.That(track.Lines.Count, Is.EqualTo(2));
            var first = track.Lines[0];
            Assert.That((first.Start, first.End), Is.EqualTo((1.0, 4.5)));
            Assert.That(Words(first), Is.EqualTo("First line\nsecond row"));
            Assert.That(first.Spans.Select(s => s.Italic), Is.EqualTo(new[] { false, true, false }));
            var second = track.Lines[1];
            Assert.That(second.Alignment, Is.EqualTo(8));
            Assert.That(Words(second), Is.EqualTo("red & plain"));
            Assert.That(second.Spans[0].Primary, Is.EqualTo(new Color32(255, 0, 0, 255)));
            Assert.That(second.Spans[1].Primary, Is.EqualTo(new Color32(255, 255, 255, 255)));
        }

        [Test]
        public void VttCuesSkipNotesAndTimeTheirWords()
        {
            var track = Read("WEBVTT\n\nNOTE a note\n\nintro\n00:01.000 --> 00:03.000 align:start\n<v Singer><c.yellow>Yo</c> ho <00:02.000>hey\n\n01:00:00.000 --> 01:00:01.000\n<b>late</b>\n", ".vtt");
            Assert.That(track.Lines.Select(Words), Is.EqualTo(new[] { "Yo ho hey", "late" }));
            var spans = track.Lines[0].Spans;
            Assert.That(spans[0].Primary, Is.EqualTo(new Color32(255, 255, 0, 255)));
            // Before the first time the words are sung from the cue's start.
            Assert.That(spans.Select(s => (s.Karaoke, s.KaraokeStart, s.KaraokeEnd)),
                Is.EqualTo(new[] { (KaraokeKind.Sweep, 0.0, 1.0), (KaraokeKind.Sweep, 0.0, 1.0), (KaraokeKind.Sweep, 1.0, 2.0) }));
            Assert.That(track.Lines[1].Start, Is.EqualTo(3600));
        }

        const string Script = "[Script Info]\nScriptType: v4.00+\nPlayResX: 1280\nPlayResY: 720\nWrapStyle: 0\n\n" +
            "[V4+ Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\n" +
            "Style: Default,Arial,48,&H00FFFFFF,&H000000FF,&H00000000,&H80000000,-1,0,0,0,100,100,0,0,1,3,2,2,20,20,30,1\n" +
            "Style: Top,Arial,40,&H0000FFFF,&H00FF0000,&H00202020,&H00000000,0,1,0,0,100,100,0,0,3,2,0,8,10,10,15,1\n\n" +
            "[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n";

        [Test]
        public void AssStylesAndCanvas()
        {
            var track = Read(Script + "Dialogue: 0,0:00:01.00,0:00:03.50,Default,,0,0,0,,Hello, world\nComment: 0,0:00:01.00,0:00:03.50,Default,,0,0,0,,hidden\nDialogue: 1,0:00:02.00,0:00:04.00,Top,,40,0,0,,Up\\Nthere\\hnow\n", ".ass");
            Assert.That((track.Width, track.Height), Is.EqualTo((1280f, 720f)));
            Assert.That(track.Lines.Count, Is.EqualTo(2));
            var hello = track.Lines[0];
            Assert.That(Words(hello), Is.EqualTo("Hello, world"), "the text keeps its commas");
            Assert.That((hello.Start, hello.End), Is.EqualTo((1.0, 3.5)));
            Assert.That(hello.Style.FontSize, Is.EqualTo(48));
            Assert.That(hello.Style.Secondary, Is.EqualTo(new Color32(255, 0, 0, 255)), "&HAABBGGRR");
            Assert.That(hello.Style.Back, Is.EqualTo(new Color32(0, 0, 0, 127)), "ASS alpha counts transparency");
            Assert.That((hello.Style.OutlineWidth, hello.Style.Shadow, hello.Alignment, hello.MarginV), Is.EqualTo((3f, 2f, 2, 30f)));
            var up = track.Lines[1];
            Assert.That(Words(up), Is.EqualTo("Up\nthere now"));
            Assert.That(up.Layer, Is.EqualTo(1));
            Assert.That((up.Alignment, up.MarginL, up.MarginR), Is.EqualTo((8, 40f, 10f)), "an event's margin replaces the style's unless 0");
            Assert.That(up.Style.BorderStyle, Is.EqualTo(3));
            Assert.That(up.Spans[0].Italic, Is.True);
            Assert.That(up.Spans[0].Primary, Is.EqualTo(new Color32(255, 255, 0, 255)));
        }

        [Test]
        public void AssKaraokeSyllables()
        {
            var track = Read(Script + "Dialogue: 0,0:00:10.00,0:00:14.00,Default,,0,0,0,,{\\k50}ka{\\kf100}ra{\\c&H0000FF&}o{\\K25\\ko30}ke{\\k20}!\n", ".ass");
            var spans = track.Lines[0].Spans;
            Assert.That(spans.Select(s => s.Text), Is.EqualTo(new[] { "ka", "ra", "o", "ke", "!" }));
            Assert.That(spans.Select(s => s.Karaoke), Is.EqualTo(new[] { KaraokeKind.Fill, KaraokeKind.Sweep, KaraokeKind.Sweep, KaraokeKind.Outline, KaraokeKind.Fill }));
            // \K25 then \ko30 in one block: the second starts where the first ends.
            Assert.That(spans.Select(s => (System.Math.Round(s.KaraokeStart, 6), System.Math.Round(s.KaraokeEnd, 6))),
                Is.EqualTo(new[] { (0.0, .5), (.5, 1.5), (.5, 1.5), (1.75, 2.05), (2.05, 2.25) }));
            Assert.That(spans[2].Primary, Is.EqualTo(new Color32(255, 0, 0, 255)), "\\c is &HBBGGRR&");
        }

        [Test]
        public void AssPlacementFadesAndLineLevelLooks()
        {
            var track = Read(Script +
                "Dialogue: 0,0:00:00.00,0:00:02.00,Default,,0,0,0,,{\\pos(100,200)\\an7\\fad(500,1000)\\3c&H00FF00&\\bord5}a{\\3c&H0000FF&\\bord1}b{note}\n" +
                "Dialogue: 0,0:00:00.00,0:00:02.00,Default,,0,0,0,,{\\move(0,0,100,50,500,1500)\\a6\\1a&H80&}m{\\p1}m 0 0 l 1 1{\\p0}\n" +
                "Dialogue: 0,0:00:00.00,0:00:02.00,Default,,0,0,0,,{\\fs20}small{\\r}{\\i1}{\\rTop}top\n", ".ass");
            var placed = track.Lines[0];
            Assert.That(placed.Position, Is.EqualTo(new Vector2(100, 200)));
            Assert.That(placed.Alignment, Is.EqualTo(7));
            Assert.That(Words(placed), Is.EqualTo("ab"), "a block without tags is a comment");
            // Border and outline colour come from before the first words only.
            Assert.That((placed.Style.Outline, placed.Style.OutlineWidth), Is.EqualTo((new Color32(0, 255, 0, 255), 5f)));
            Assert.That(placed.Opacity(0.25), Is.EqualTo(.5f).Within(1e-4));
            Assert.That(placed.Opacity(1), Is.EqualTo(1));
            Assert.That(placed.Opacity(1.5), Is.EqualTo(.5f).Within(1e-4));

            var moving = track.Lines[1];
            Assert.That(moving.Alignment, Is.EqualTo(8), "SSA \\a6 is top centre");
            Assert.That(moving.PositionAt(0.25), Is.EqualTo(new Vector2(0, 0)));
            Assert.That(moving.PositionAt(1), Is.EqualTo(new Vector2(50, 25)));
            Assert.That(moving.PositionAt(1.9), Is.EqualTo(new Vector2(100, 50)));
            Assert.That(Words(moving), Is.EqualTo("m"), "drawings are left out");
            Assert.That(moving.Spans[0].Primary.a, Is.EqualTo(127));

            var reset = track.Lines[2];
            // \r goes back to the line's style, \rTop to Top's (italic): the \i1 between is undone.
            Assert.That(reset.Spans.Select(s => (s.Text, s.FontSize, s.Italic)), Is.EqualTo(new[] { ("small", 20f, false), ("top", 40f, true) }));
            Assert.That(reset.Spans[1].Primary, Is.EqualTo(new Color32(255, 255, 0, 255)), "\\rTop takes the Top style");
        }

        [Test]
        public void SsaStylesUseTheLegacyAlignmentAndMissingCanvasesDefault()
        {
            var track = Read("[Script Info]\nScriptType: v4.00\n\n[V4 Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, TertiaryColour, BackColour, Bold, Italic, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, AlphaLevel, Encoding\n" +
                "Style: Default,Arial,20,16777215,255,0,0,0,0,1,2,0,6,10,10,10,0,1\n\n[Events]\nFormat: Marked, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: Marked=0,0:00:01.00,0:00:02.00,Default,,0000,0000,0000,,old\n", ".ssa");
            Assert.That((track.Width, track.Height), Is.EqualTo((384f, 288f)));
            Assert.That(track.Lines.Single().Alignment, Is.EqualTo(8), "SSA 6 is top centre");
            Assert.That(track.Lines.Single().Style.Primary, Is.EqualTo(new Color32(255, 255, 255, 255)), "decimal colours");
            Assert.That(Read("[Script Info]\nPlayResX: 1280\n", ".ass").Height, Is.EqualTo(1024));
            Assert.That(Read("[Script Info]\nPlayResY: 1080\n", ".ass").Width, Is.EqualTo(1440));
        }

        [Test]
        public void TracksMergeOntoTheFirstCanvasAndShowInLayerOrder()
        {
            var ass = Read(Script + "Dialogue: 2,0:00:01.00,0:00:05.00,Default,,0,0,0,,{\\pos(640,360)}over\nDialogue: 0,0:00:02.00,0:00:05.00,Default,,0,0,0,,under\n", ".ass");
            var lrc = Read("[00:03.00]plain\n", ".lrc");
            var merged = LyricTrack.Merge(new[] { ass, lrc });
            Assert.That((merged.Width, merged.Height), Is.EqualTo((1280f, 720f)));
            var plain = merged.Lines.Single(l => Words(l) == "plain");
            Assert.That(plain.Style.FontSize, Is.EqualTo(new LyricStyle().FontSize * 720 / 1080f).Within(1e-4));
            var shown = new System.Collections.Generic.List<LyricLine>();
            merged.Shown(3.5, shown);
            Assert.That(shown.Select(Words), Is.EqualTo(new[] { "under", "plain", "over" }));
            merged.Shown(0.5, shown);
            Assert.That(shown, Is.Empty);
        }

        [Test]
        public void UnknownExtensionsAreNotLyrics()
        {
            Assert.That(Read("[00:01.00]x", ".txt"), Is.Null);
            Assert.That(LyricFile.IsLyricFile("a/b.ASS"), Is.True);
            Assert.That(Read("not a subtitle", ".srt").IsEmpty, Is.True);
        }
    }
}
