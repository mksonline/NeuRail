using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Services;

/// <summary>The speech and video contracts of M13.2 (plan §3 C1–C3): word timings, WAV audio and the records' rules.</summary>
public sealed class SpeechAndVideoTests
{
    [Fact]
    public void Estimate_Sentence_IsMonotonicInsideTheDurationWithPausesAfterPunctuation()
    {
        const string text = "Revenue grew, every quarter. Q3 is 12% up!";

        var timings = WordTimings.Estimate(text, TimeSpan.FromSeconds(4));

        Assert.Equal(["Revenue", "grew", "every", "quarter", "Q3", "is", "12", "up"], timings.Select(timing => text[timing.From..timing.To]));
        for (var index = 1; index < timings.Count; index++)
        {
            Assert.True(timings[index].Start >= timings[index - 1].Start + timings[index - 1].Length);
        }

        Assert.True(timings[^1].Start + timings[^1].Length <= TimeSpan.FromSeconds(4));
        var afterComma = timings[2].Start - (timings[1].Start + timings[1].Length);
        var afterStop = timings[4].Start - (timings[3].Start + timings[3].Length);
        var noPause = timings[3].Start - (timings[2].Start + timings[2].Length);
        Assert.True(noPause < TimeSpan.FromMilliseconds(1));
        Assert.True(afterStop > afterComma && afterComma > TimeSpan.FromMilliseconds(100));
    }

    [Theory]
    [InlineData("", 3)]
    [InlineData("... !!", 3)]
    [InlineData("Words here", 0)]
    public void Estimate_NothingToSayOrNoTime_IsEmpty(string text, int seconds) =>
        Assert.Empty(WordTimings.Estimate(text, TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData("note", 1)]
    [InlineData("revenue", 3)]
    [InlineData("the", 1)]
    [InlineData("rhythm", 1)]
    [InlineData("2026", 4)]
    [InlineData("into", 2)]
    public void Syllables_Word_CountsVowelGroups(string word, int expected) => Assert.Equal(expected, WordTimings.Syllables(word));

    [Fact]
    public void Words_PunctuationAround_IsLeftOut() =>
        Assert.Equal([(1, 6), (10, 15)], WordTimings.Words("\"hello,\" (world)"));

    [Fact]
    public void Wav_RoundTrip_KeepsFormatAndSamples()
    {
        var audio = new WavAudio(16000, 1, new byte[32000]);

        var read = WavAudio.Read(audio.ToWav());

        Assert.Equal((16000, 1, 32000), (read.SampleRate, read.Channels, read.Samples.Length));
        Assert.Equal(TimeSpan.FromSeconds(1), read.Duration);
    }

    [Fact]
    public void Wav_StreamedSizeAndExtraChunks_ReadsTheRest()
    {
        var wav = new WavAudio(8000, 2, new byte[400]).ToWav();
        var list = new byte[] { (byte)'L', (byte)'I', (byte)'S', (byte)'T', 3, 0, 0, 0, 1, 2, 3, 0 };
        var withList = wav[..36].Concat(list).Concat(wav[36..]).ToArray();
        BitConverter.GetBytes(uint.MaxValue).CopyTo(withList, 36 + list.Length + 4);

        var read = WavAudio.Read(withList);

        Assert.Equal((8000, 2, 400), (read.SampleRate, read.Channels, read.Samples.Length));
    }

    [Theory]
    [InlineData("notriff")]
    [InlineData("8bit")]
    [InlineData("nodata")]
    [InlineData("dataFirst")]
    [InlineData("shortFormat")]
    public void Wav_Malformed_IsRefused(string kind)
    {
        var wav = new WavAudio(8000, 1, new byte[16]).ToWav();
        switch (kind)
        {
            case "notriff":
                wav[0] = (byte)'X';
                break;
            case "8bit":
                wav[34] = 8;
                break;
            case "nodata":
                wav = wav[..36];
                break;
            case "dataFirst":
                wav = [.. wav[..12], .. wav[36..]];
                break;
            case "shortFormat":
                wav = wav[..30];
                break;
        }

        Assert.Throws<WidgetException>(() => WavAudio.Read(wav));
    }

    [Fact]
    public void Wav_TooLarge_IsRefused() =>
        Assert.Throws<WidgetException>(() => WavAudio.Read(new byte[WavAudio.MaxBytes + 1]));

    [Fact]
    public void Join_ClipsWithSilence_PutsEachClipAtItsPlace()
    {
        var clip = new WavAudio(8000, 1, Enumerable.Repeat((byte)7, 1600).ToArray());

        var joined = WavAudio.Join([(TimeSpan.Zero, clip), (TimeSpan.FromSeconds(0.5), clip)], 8000, 1, TimeSpan.FromSeconds(1));

        Assert.Equal(TimeSpan.FromSeconds(0.1 + 0.5 + 0.1 + 1), joined.Duration);
        Assert.Equal(7, joined.Samples.Span[0]);
        Assert.Equal(0, joined.Samples.Span[1600]);
        Assert.Equal(7, joined.Samples.Span[1600 + 8000]);
        Assert.Equal(TimeSpan.FromSeconds(2), WavAudio.Silence(TimeSpan.FromSeconds(2), 8000, 2).Duration);
    }

    [Fact]
    public void Join_DifferentFormats_IsRefused() =>
        Assert.Throws<WidgetException>(() => WavAudio.Join(
            [(TimeSpan.Zero, new WavAudio(8000, 1, new byte[2])), (TimeSpan.Zero, new WavAudio(16000, 1, new byte[2]))], 8000, 1, TimeSpan.Zero));

    [Fact]
    public void Join_TooLong_IsRefused() =>
        Assert.Throws<WidgetException>(() => WavAudio.Silence(TimeSpan.FromHours(10), 48000, 2));

    [Fact]
    public void Records_Defaults_FollowThePlan()
    {
        Assert.Equal(("1080p30", 1920 * 1080 * 4), (VideoFormat.Final.Name, VideoFormat.Final.FrameBytes));
        Assert.Equal("540p15", VideoFormat.Draft.Name);
        Assert.True(new VideoEncoderStatus(true, "libx264", true).Ready);
        Assert.False(new VideoEncoderStatus(true, null, true).Ready);
        Assert.False(new VideoEncoderStatus(true, "libx264", false).Ready);
        Assert.True(SpeechSource.Local.IsLocalEngine);
        Assert.False(new SpeechSource(new CredentialRef("Speech")).IsLocalEngine);
        Assert.Equal(1, new SpeechRequest("Hi", "slt", "en").Rate);
        var element = new DoodleElement("title", DoodleElementKind.Text, new DoodleBox(10, 20, 300, 100)) { FontSize = 40 };
        Assert.Equal((50, 60, 110), (element.LineHeight, element.Baseline(0), element.Baseline(1)));
        Assert.Equal(7, new DoodleStroke([new(0, 0), new(3, 4), new(3, 6)], 2, DoodleInk.Ink).Length);
        Assert.Equal(24, new DoodleStroke([new(0, 0), new(6, 0), new(6, 6), new(0, 6)], 2, DoodleInk.Ink) { Closed = true }.Length);
        Assert.Equal("#1F6FEB", DoodleStyle.Final.Accent);
    }
}
