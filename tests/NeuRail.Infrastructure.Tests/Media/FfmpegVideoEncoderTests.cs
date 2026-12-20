using System.Text;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Media;
using NeuRail.Infrastructure.Readiness;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Media;

/// <summary>
/// The FFmpeg encoder (M13.2b): fixed argument templates with only file and pipe protocols, the encoder check, and the
/// segment, join and picture runs through a stand-in program (tests never need FFmpeg installed).
/// </summary>
public sealed class FfmpegVideoEncoderTests : IAsyncLifetime
{
    private const string Windows = """
        if exist voice.wav (
          findstr "^" > nul
          copy /y voice.wav segment.mp4 >nul
          exit /b 0
        )
        if exist list.txt (
          copy /y list.txt video.mp4 >nul
          exit /b 0
        )
        if exist picture.png (
          copy /y "%~dp0picture.rgba" picture.rgba >nul
          exit /b 0
        )
        echo  V....D libx264              libx264 H.264
        echo  A....D aac                  AAC (Advanced Audio Coding)
        """;

    private const string Unix = """
        if [ -f voice.wav ]; then cat > /dev/null; cp voice.wav segment.mp4; exit 0; fi
        if [ -f list.txt ]; then cp list.txt video.mp4; exit 0; fi
        if [ -f picture.png ]; then cp "$HERE/picture.rgba" picture.rgba; exit 0; fi
        echo " V....D libx264              libx264 H.264"
        echo " A....D aac                  AAC (Advanced Audio Coding)"
        """;

    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await TestHost.StartAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public void Encoders_List_PicksTheBestH264AndAac()
    {
        var status = FfmpegVideoEncoder.Encoders(" V....D libopenh264          OpenH264\n V....D libx264 H.264\n A....D aac AAC\n ------\nEncoders:\n");

        Assert.Equal(new VideoEncoderStatus(true, "libx264", true), status);
        Assert.False(FfmpegVideoEncoder.Encoders(" A....D aac AAC\n").Ready);
        Assert.False(FfmpegVideoEncoder.Encoders(" V....D libx264 H.264\n").Ready);
    }

    [Theory]
    [InlineData(false, "libx264", "veryfast", "20")]
    [InlineData(true, "libx264", "ultrafast", "28")]
    public void SegmentArguments_Request_AreAFixedTemplate(bool draft, string encoder, string preset, string crf)
    {
        var format = draft ? VideoFormat.Draft : VideoFormat.Final;

        var arguments = FfmpegVideoEncoder.SegmentArguments(new VideoSegmentRequest(format, new byte[4], TimeSpan.FromSeconds(12.3456), draft), encoder);

        Assert.Equal(["-protocol_whitelist", "pipe", "-f", "rawvideo"], arguments.Skip(4).Take(4));
        Assert.Contains($"{format.Width}x{format.Height}", arguments);
        Assert.Equal(preset, arguments[arguments.ToList().IndexOf("-preset") + 1]);
        Assert.Equal(crf, arguments[arguments.ToList().IndexOf("-crf") + 1]);
        Assert.Equal("12.346", arguments[arguments.ToList().IndexOf("-t") + 1]);
        Assert.Equal("segment.mp4", arguments[^1]);
        Assert.Equal(2, arguments.Count(argument => argument == "-protocol_whitelist"));
        Assert.Equal("1073741824", arguments[arguments.ToList().IndexOf("-fs") + 1]);
        Assert.Contains("-b:v", FfmpegVideoEncoder.SegmentArguments(new VideoSegmentRequest(format, new byte[4], TimeSpan.FromSeconds(1), draft), "libopenh264"));
    }

    [Fact]
    public void JoinArguments_PlainMusicAndCaptions_CopyTheVideo()
    {
        var plain = FfmpegVideoEncoder.JoinArguments(new VideoJoinRequest([new byte[1]], null, null));
        var music = new VideoMusic("ID3abc"u8.ToArray(), "wav", -18, [(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20))]);
        var full = FfmpegVideoEncoder.JoinArguments(new VideoJoinRequest([new byte[1]], music, "1\n") { Duration = TimeSpan.FromSeconds(60) });

        Assert.Equal(["-map", "0:v", "-c:v", "copy", "-map", "0:a", "-c:a", "copy"], plain.Skip(12).Take(8));
        Assert.Equal(["-f", "mp3", "-i", "music.mp3"], full.Skip(full.ToList().IndexOf("music.mp3") - 3).Take(4));
        Assert.Equal("video.mp4", full[^1]);
        Assert.Contains("-fs", full);
        Assert.Contains("[mix]", full);
        Assert.Equal("2:s", full[full.ToList().IndexOf("mov_text") - 2]);
        Assert.Equal(3, full.Count(argument => argument == "-protocol_whitelist"));
        Assert.DoesNotContain(full, argument => argument.Contains("http", StringComparison.Ordinal));
        var graph = FfmpegVideoEncoder.MusicFilter(music, 1, TimeSpan.FromSeconds(60));
        Assert.Contains("volume=-18dB", graph, StringComparison.Ordinal);
        Assert.Contains("between(t\\,10\\,20)", graph, StringComparison.Ordinal);
        Assert.Contains("afade=t=out:st=58:d=2", graph, StringComparison.Ordinal);
        Assert.EndsWith("[0:a][music]amix=inputs=2:duration=first:normalize=0[mix]", graph, StringComparison.Ordinal);
        Assert.DoesNotContain("enable", FfmpegVideoEncoder.MusicFilter(music with { Muted = [], Extension = "wav" }, 1, TimeSpan.FromSeconds(1)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new byte[] { 0x49, 0x44, 0x33, 4 }, ".mp3", "mp3")]
    [InlineData(new byte[] { 0xFF, 0xFB, 0x90 }, ".mp3", "mp3")]
    [InlineData(new byte[] { 0, 0, 0, 32, 0x66, 0x74, 0x79, 0x70, 0x4D }, ".m4a", "mov")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x41, 0x56, 0x45 }, ".wav", "wav")]
    public void MusicFormat_KnownHeaders_PinTheDemuxer(byte[] content, string extension, string demuxer) =>
        Assert.Equal((extension, demuxer), FfmpegVideoEncoder.MusicFormat(content));

    [Fact]
    public async Task JoinAsync_MusicThatIsNoAudioFile_IsRefusedBeforeFfmpeg()
    {
        Assert.Null(FfmpegVideoEncoder.MusicFormat("#EXTM3U\n/etc/passwd"u8));
        Assert.Null(FfmpegVideoEncoder.MusicFormat("RIFF0000AVI "u8));
        Assert.Null(FfmpegVideoEncoder.MusicFormat([0xFF]));
        using var program = new FakeProgram(Windows, Unix);
        Pin(program.Path);
        var encoder = _host.Services.GetRequiredService<IVideoEncoder>();
        using var video = new MemoryStream();

        var error = await Assert.ThrowsAsync<WidgetException>(() => encoder.JoinAsync(new VideoJoinRequest([new byte[1]], new VideoMusic("<MPD>"u8.ToArray(), ".mp3", -18, []), null), video, Token));

        Assert.Contains("isn't an MP3, M4A or WAV", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(4000, 2000, 1000, 1000, 1000, 500)]
    [InlineData(100, 50, 1000, 1000, 100, 50)]
    [InlineData(10, 4000, 100, 100, 1, 100)]
    public void Fit_Picture_KeepsItsShapeAndNeverGrows(int width, int height, int maxWidth, int maxHeight, int fitWidth, int fitHeight) =>
        Assert.Equal((fitWidth, fitHeight), FfmpegVideoEncoder.Fit(width, height, maxWidth, maxHeight));

    [Fact]
    public void DecodeArguments_Picture_ScaleToRawRgba() =>
        Assert.Equal(
            ["-hide_banner", "-loglevel", "error", "-y", "-protocol_whitelist", "file", "-i", "picture.png", "-frames:v", "1", "-vf", "scale=40:20:flags=area", "-fs", "3200", "-f", "rawvideo", "-pix_fmt", "rgba", "picture.rgba"],
            FfmpegVideoEncoder.DecodeArguments("picture.png", 40, 20));

    [Fact]
    public async Task Run_StandInFfmpeg_ChecksEncodesJoinsAndDecodes()
    {
        using var program = new FakeProgram(Windows, Unix);
        program.Add("picture.rgba", Enumerable.Repeat((byte)7, 4 * 2 * 4).ToArray());
        Pin(program.Path);
        var encoder = _host.Services.GetRequiredService<IVideoEncoder>();
        var format = new VideoFormat(4, 2, 5);
        var wav = WavAudio.Silence(TimeSpan.FromSeconds(1), 8000, 1).ToWav();

        var status = await encoder.CheckAsync(Token);
        using var segment = new MemoryStream();
        await encoder.EncodeSegmentAsync(new VideoSegmentRequest(format, wav, TimeSpan.FromSeconds(1), Draft: true), Frames(format, 5), segment, Token);
        using var video = new MemoryStream();
        await encoder.JoinAsync(new VideoJoinRequest([segment.ToArray(), segment.ToArray()], new VideoMusic(new byte[] { 0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'M', (byte)'4', (byte)'A' }, ".mp3", -18, []), "1\n00:00:00,000 --> 00:00:01,000\nHi\n"), video, Token);
        var picture = await encoder.DecodePictureAsync(Png(8, 4), 4, 4, Token);

        Assert.Equal(new VideoEncoderStatus(true, "libx264", true), status);
        Assert.Equal(wav, segment.ToArray());
        Assert.Equal("file 'segment-0001.mp4'\nfile 'segment-0002.mp4'\n", Encoding.UTF8.GetString(video.ToArray()));
        Assert.Equal((4, 2), (picture.Width, picture.Height));
        Assert.Equal(7, picture.Rgba.Span[0]);
    }

    [Fact]
    public async Task Run_NoFfmpegOrNoEncoder_SaysWhatToInstall()
    {
        Pin(null);
        var missing = new FfmpegVideoEncoder(_host.Services.GetRequiredService<MediaPrograms>());
        using var noAac = new FakeProgram("echo  V....D libx264 H.264", "echo \" V....D libx264 H.264\"");

        Assert.False((await missing.CheckAsync(Token)).Found);
        Assert.Equal("FFmpeg isn't installed on this server.", (await Assert.ThrowsAsync<WidgetException>(() => missing.JoinAsync(new VideoJoinRequest([new byte[1]], null, null), Stream.Null, Token))).Message);
        Pin(noAac.Path);
        var partial = new FfmpegVideoEncoder(_host.Services.GetRequiredService<MediaPrograms>());
        Assert.Contains("no H.264 or no AAC", (await Assert.ThrowsAsync<WidgetException>(() => partial.EncodeSegmentAsync(new VideoSegmentRequest(new VideoFormat(4, 2, 5), new byte[4], TimeSpan.FromSeconds(1), true), Frames(new VideoFormat(4, 2, 5), 1), Stream.Null, Token))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_BadInputs_AreRefusedBeforeOrAfterFfmpeg()
    {
        using var program = new FakeProgram(Windows, Unix);
        program.Add("picture.rgba", new byte[3]);
        Pin(program.Path);
        var encoder = new FfmpegVideoEncoder(_host.Services.GetRequiredService<MediaPrograms>());

        await Assert.ThrowsAsync<WidgetException>(() => encoder.JoinAsync(new VideoJoinRequest([], null, null), Stream.Null, Token));
        await Assert.ThrowsAsync<WidgetException>(() => encoder.DecodePictureAsync("GIF89a"u8.ToArray(), 10, 10, Token));
        await Assert.ThrowsAsync<WidgetException>(() => encoder.DecodePictureAsync(Png(20000, 10), 10, 10, Token));
        var noOutput = await Assert.ThrowsAsync<WidgetException>(() => encoder.DecodePictureAsync(Png(8, 4), 4, 4, Token));
        Assert.Equal("FFmpeg couldn't read a picture.", noOutput.Message);
    }

    private static async IAsyncEnumerable<VideoFrame> Frames(VideoFormat format, int count)
    {
        await Task.Yield();
        yield return new VideoFrame(new byte[format.FrameBytes], count);
    }

    private static byte[] Png(int width, int height)
    {
        var bytes = new byte[32];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(bytes, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16), (uint)width);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), (uint)height);
        return bytes;
    }

    private void Pin(string? ffmpeg) =>
        _host.Services.GetRequiredService<EnvironmentDetector>().Pin(
        [
            new ComponentStatus(EnvironmentDetector.Components.First(component => component.Id == EnvironmentDetector.Ffmpeg), ffmpeg is not null, null, "ffmpeg", ffmpeg),
        ]);
}
