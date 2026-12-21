using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Media;
using NeuRail.Infrastructure.Readiness;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Media;

/// <summary>
/// The FFmpeg MP3 encoder (M13.3): the encoder check, fixed argument templates with only the file protocol and pinned
/// demuxers, no tags or Xing frame, Doodle Video's music filter, and a run through a stand-in program.
/// </summary>
public sealed class FfmpegAudioEncoderTests : IAsyncLifetime
{
    private const string Windows = """
        if exist voice.wav (
          copy /y voice.wav audio.mp3 >nul
          exit /b 0
        )
        echo  A....D libshine             libshine MP3
        echo  A....D libmp3lame           libmp3lame MP3 (MPEG audio layer 3)
        """;

    private const string Unix = """
        if [ -f voice.wav ]; then cp voice.wav audio.mp3; exit 0; fi
        echo " A....D libshine             libshine MP3"
        echo " A....D libmp3lame           libmp3lame MP3 (MPEG audio layer 3)"
        """;

    private static readonly byte[] Wav = WavAudio.Silence(TimeSpan.FromSeconds(1), 8000, 1).ToWav();

    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await TestHost.StartAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public void Encoders_PicksTheBestMp3Encoder()
    {
        Assert.Equal(new AudioEncoderStatus(true, "libmp3lame"), FfmpegAudioEncoder.Encoders(" A....D libshine x\n A....D libmp3lame y\n V....D libx264 z\n"));
        Assert.Equal(new AudioEncoderStatus(true, "libshine"), FfmpegAudioEncoder.Encoders(" A....D libshine x\n"));
        Assert.False(FfmpegAudioEncoder.Encoders(" V....D libmp3lame not audio\n A....D aac AAC\n").Ready);
    }

    [Fact]
    public void Arguments_Voice_ConstantBitrateMp3WithoutTags() =>
        Assert.Equal(
            ["-hide_banner", "-loglevel", "error", "-y", "-protocol_whitelist", "file", "-f", "wav", "-i", "voice.wav", "-map", "0:a",
                "-c:a", "libmp3lame", "-b:a", "48k", "-ar", "22050", "-ac", "1", "-write_xing", "0", "-id3v2_version", "0", "-write_id3v1", "0",
                "-fs", "536870912", "-f", "mp3", "audio.mp3"],
            FfmpegAudioEncoder.Arguments(new Mp3EncodeRequest(Wav, Mp3Format.Draft), "libmp3lame"));

    [Fact]
    public void Arguments_Music_LoopsAndMixesItUnderTheVoice()
    {
        var mp3 = new byte[] { 0xFF, 0xFB, 0x90, 0xC0 };
        var request = new Mp3EncodeRequest(mp3, Mp3Format.Final) { Music = new VideoMusic("RIFF\0\0\0\0WAVE"u8.ToArray(), ".wav", -18, []), Duration = TimeSpan.FromSeconds(30) };

        var arguments = FfmpegAudioEncoder.Arguments(request, "libmp3lame");

        Assert.Equal(["-f", "mp3", "-i", "voice.mp3"], arguments.Skip(6).Take(4));
        Assert.Equal(["-protocol_whitelist", "file", "-stream_loop", "-1", "-f", "wav", "-i", "music.wav", "-filter_complex"], arguments.Skip(10).Take(9));
        Assert.EndsWith("[0:a][music]amix=inputs=2:duration=first:normalize=0[mix]", arguments[19], StringComparison.Ordinal);
        Assert.Contains("volume=-18dB", arguments[19], StringComparison.Ordinal);
        Assert.Equal(["-map", "[mix]", "-c:a", "libmp3lame", "-b:a", "128k", "-ar", "44100"], arguments.Skip(20).Take(8));
    }

    [Fact]
    public void VoiceFile_RefusesAnythingButWavOrMp3() =>
        Assert.Throws<WidgetException>(() => FfmpegAudioEncoder.VoiceFile("#EXTM3U\nfile.mp3"u8));

    [Fact]
    public async Task Run_StandInFfmpeg_ChecksAndEncodes()
    {
        using var program = new FakeProgram(Windows, Unix);
        Pin(program.Path);
        var encoder = _host.Services.GetRequiredService<IAudioEncoder>();

        var status = await encoder.CheckAsync(Token);
        using var output = new MemoryStream();
        await encoder.EncodeMp3Async(new Mp3EncodeRequest(Wav, Mp3Format.Final), output, Token);

        Assert.Equal(new AudioEncoderStatus(true, "libmp3lame"), status);
        Assert.Equal(Wav, output.ToArray());
    }

    [Fact]
    public async Task Run_NoFfmpegOrNoMp3Encoder_SaysWhatToInstall()
    {
        Pin(null);
        var missing = new FfmpegAudioEncoder(_host.Services.GetRequiredService<MediaPrograms>());
        using var noMp3 = new FakeProgram("echo  A....D aac AAC", "echo \" A....D aac AAC\"");

        Assert.False((await missing.CheckAsync(Token)).Found);
        Assert.Equal("FFmpeg isn't installed on this server.", (await Assert.ThrowsAsync<WidgetException>(() => missing.EncodeMp3Async(new Mp3EncodeRequest(Wav, Mp3Format.Final), Stream.Null, Token))).Message);
        Pin(noMp3.Path);
        var partial = new FfmpegAudioEncoder(_host.Services.GetRequiredService<MediaPrograms>());
        Assert.Contains("no MP3 encoder", (await Assert.ThrowsAsync<WidgetException>(() => partial.EncodeMp3Async(new Mp3EncodeRequest(Wav, Mp3Format.Final), Stream.Null, Token))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_FfmpegWritesNothing_Throws()
    {
        using var program = new FakeProgram("echo  A....D libmp3lame MP3", "echo \" A....D libmp3lame MP3\"");
        Pin(program.Path);
        var encoder = new FfmpegAudioEncoder(_host.Services.GetRequiredService<MediaPrograms>());

        var error = await Assert.ThrowsAsync<WidgetException>(() => encoder.EncodeMp3Async(new Mp3EncodeRequest(Wav, Mp3Format.Final), Stream.Null, Token));

        Assert.Equal("FFmpeg wrote no audio.", error.Message);
    }

    private void Pin(string? ffmpeg) =>
        _host.Services.GetRequiredService<EnvironmentDetector>().Pin(
        [
            new ComponentStatus(EnvironmentDetector.Components.First(component => component.Id == EnvironmentDetector.Ffmpeg), ffmpeg is not null, null, "ffmpeg", ffmpeg),
        ]);
}
