using NeuRail.Core.Model;
using System.Text;
using Microsoft.Extensions.AI;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.TestKit.Media;
using NeuRail.Widgets.Media;
using NeuRail.Widgets.Media.Narration;
using NeuRail.Widgets.Media.Shared;
using NeuRail.Widgets.Tests.Models;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>
/// Audio Narration, M13.3 (R3.13, R3.21, R3.25): a deck or a document to an MP3 with ID3 chapters, voice and audio kept
/// per line and chapter, script previews, drafts, the document clean-up, narration notes, music and the voice rules.
/// </summary>
public sealed class AudioNarrationWidgetTests
{
    private const string Report = """
        # Field Service Report

        ## Contents

        1. Summary .......... 1
        2. Findings .......... 2

        ## Summary

        The field service team visited 40 sites in the third quarter. Most visits were routine, and every site passed its safety check.

        ## Findings

        Response times improved in every region. The northern region had the longest drive times, so the team added a second van there.

        Table 1: Visits by region

        | Region | Visits |
        |---|---|
        | North | 12 |
        | South | 18 |
        | West | 10 |

        ## Appendix B

        The legal notice goes here and should not be read aloud.
        """;

    private readonly ByteStores _stores = new();
    private readonly MemoryArtifactStore _artifacts = new();
    private readonly FakeSpeechEngines _engines = new();
    private readonly FakeAudioEncoder _encoder = new();

    public AudioNarrationWidgetTests() => _stores.Files["Decks/steering-q3.pptx"] = "pptx";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private FakeSpeechEngine Local => (FakeSpeechEngine)_engines.Local!;

    [Fact]
    public async Task Execute_DeckNarrated_KeepsAnMp3WithAChapterPerSlideAndATranscript()
    {
        var harness = await DeckHarnessAsync();

        await harness.RunAsync(Token);

        var audioFile = harness.Output(w => w.Audio)!;
        Assert.Equal(("steering-q3.narration.mp3", "steering-q3.narration"), (audioFile.Name, audioFile.Family));
        var mp3 = _artifacts.Bytes(audioFile);
        var tag = Id3(mp3);
        Assert.Contains("CTOC", tag, StringComparison.Ordinal);
        Assert.Equal(5, CountOf(tag, "CHAP"));
        Assert.Contains(Utf16("Revenue vs target"), tag, StringComparison.Ordinal);
        Assert.Contains(Utf16("Q3 update"), tag, StringComparison.Ordinal);
        var audio = Mp3File.Read(mp3);
        Assert.Equal((44100, 1), (audio.SampleRate, audio.Channels));
        Assert.Equal(5, _encoder.Requests.Count);
        Assert.All(_encoder.Requests, request => Assert.Equal(Mp3Format.Final, request.Format));
        Assert.Equal(Local.Requests.Count, _artifacts.Puts.Count(draft => draft.Kind == VoiceStage.Kind));
        Assert.Contains(Local.Requests, request => request.Text.Contains("twelve percent", StringComparison.Ordinal));
        var transcript = harness.Output(w => w.TranscriptText);
        Assert.StartsWith("# Q3 update", transcript, StringComparison.Ordinal);
        Assert.Contains("## 00:00 · Order Platform Modernization", transcript, StringComparison.Ordinal);
        Assert.Contains("Revenue vs target", transcript, StringComparison.Ordinal);
        Assert.False(harness.Context.TryGetOutput(harness.Widget.TranscriptFile, out _)); // Transcript is off
        Assert.Single(_artifacts.Files);
        Assert.Equal(5, _artifacts.Puts.Count(draft => draft.Kind == ChapterAudio.Kind && draft.MediaType == "audio/mpeg"));
    }

    [Fact]
    public async Task Execute_NoOutputLinked_StillReadsTheLinkedDeck()
    {
        var harness = await DeckHarnessAsync();
        harness.Context.LinkedOutputs = new HashSet<string>();

        await harness.RunAsync(Token);

        Assert.Equal("steering-q3.narration.mp3", harness.Output(w => w.Audio)!.Name);
    }

    [Fact]
    public async Task Execute_DeckNarrated_AddsAnIntroductionAndReadsTheNotes()
    {
        var harness = await DeckHarnessAsync();

        await harness.RunAsync(Token);

        var said = string.Join(" ", Local.Requests.Select(request => request.Text));
        Assert.Contains("Q three update", Local.Requests[0].Text, StringComparison.Ordinal);
        Assert.Contains("Welcome to the Q three update.", said, StringComparison.Ordinal);
        Assert.Contains("The customer portal launched in Ontario.", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_DeckAsWritten_ReadsOnlyTheSpeakerNotes()
    {
        var harness = await DeckHarnessAsync(w => w.Mode = NarrationMode.AsWritten);

        await harness.RunAsync(Token);

        Assert.Equal("Welcome to the Q three update.", Local.Requests[0].Text);
        Assert.DoesNotContain(Local.Requests, request => request.Text.StartsWith("Next:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_Rerun_ReusesEveryLineAndChapter()
    {
        await (await DeckHarnessAsync()).RunAsync(Token);
        var lines = Local.Requests.Count;
        var second = await DeckHarnessAsync();

        await second.RunAsync(Token);

        Assert.Equal(lines, Local.Requests.Count);
        Assert.Equal(5, _encoder.Requests.Count);
        Assert.Contains(second.Traces, trace => trace.Message == $"Voice (fake): 0 characters sent for 0 lines, {lines} lines reused. Encoded 0 of 5 chapters; the rest were reused.");
        Assert.Equal(2, _artifacts.Files.Count(file => FileLink.NameOf(file) == "steering-q3.narration.mp3"));
    }

    [Fact]
    public async Task Execute_ChangedSlide_ReencodesOnlyThatChapter()
    {
        await (await DeckHarnessAsync()).RunAsync(Token);
        var manifest = DoodleDeck.Manifest();
        manifest = manifest with { Slides = [.. manifest.Slides.Select(slide => slide.Number == 5 ? slide with { Notes = DoodleDeck.Say("This is the new warehouse in Mississauga.") } : slide)] };

        await (await DeckHarnessAsync(manifest: manifest)).RunAsync(Token);

        Assert.Equal(6, _encoder.Requests.Count);
    }

    [Fact]
    public async Task Execute_TranscriptOn_KeepsTheMp3AndTranscriptInTheWorkspaceAndOutputsTheirLinks()
    {
        var harness = await DeckHarnessAsync(w => w.Transcript = true);

        await harness.RunAsync(Token);

        var audio = Assert.Single(await _artifacts.ListAsync(new ArtifactQuery { Kind = "audio", Folder = ArtifactFolder.Files }, Token));
        var transcript = Assert.Single(await _artifacts.ListAsync(new ArtifactQuery { Kind = "transcript", Folder = ArtifactFolder.Files }, Token));
        var (audioFile, transcriptFile) = (harness.Output(w => w.Audio)!, harness.Output(w => w.TranscriptFile)!);
        Assert.Equal((audio.Id, transcript.Id), (audioFile.Id, transcriptFile.Id));
        Assert.Equal(("steering-q3.narration.transcript.md", "steering-q3.narration"), (transcriptFile.Name, transcriptFile.Family));
        Assert.Equal(("audio/mpeg", (string?)null), (audio.MediaType, audio.Qualifier));
        Assert.Equal(harness.Output(w => w.TranscriptText), _artifacts.Text(transcriptFile));
    }

    [Fact]
    public async Task Execute_PlanPreview_ShowsTheScriptWithoutVoiceOrAFile()
    {
        var harness = await DeckHarnessAsync();
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.PlanPreview };

        await harness.RunAsync(Token);

        Assert.Empty(_engines.Asked);
        Assert.Empty(_encoder.Requests);
        Assert.Empty(_artifacts.Files);
        Assert.Equal("Script preview (5 chapters, script kept): no file made", Assert.Single(harness.Published).Title);
        Assert.Contains("## ~00:00 · Order Platform Modernization", harness.Output(w => w.TranscriptText), StringComparison.Ordinal);
        Assert.Contains(_artifacts.Puts, draft => draft.Kind == "script");
        Assert.False(harness.Context.TryGetOutput(harness.Widget.Audio, out _));
        Assert.False(harness.Context.TryGetOutput(harness.Widget.TranscriptFile, out _));
    }

    [Fact]
    public async Task Execute_Draft_SamplesChaptersAt22kHzWithTheLocalVoiceAndListsTheRest()
    {
        _engines.Hosted = new FakeSpeechEngine("Hosted", isLocal: false);
        var harness = await DeckHarnessAsync(w => w.VoiceSource = new CredentialRef("Hosted"));
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.Draft, Sample = SampleOptions.Default };

        await harness.RunAsync(Token);

        Assert.Empty(((FakeSpeechEngine)_engines.Hosted).Requests);
        Assert.NotEmpty(Local.Requests);
        Assert.All(_encoder.Requests, request => Assert.Equal(Mp3Format.Draft, request.Format));
        var audioFile = harness.Output(w => w.Audio)!;
        Assert.Equal(("steering-q3.narration.mp3", "draft"), (audioFile.Name, audioFile.Artifact.Qualifier));
        Assert.Equal(22050, Mp3File.Read(_artifacts.Bytes(audioFile)).SampleRate);
        Assert.InRange(_encoder.Requests.Count, 1, 4);
        Assert.Contains("Not in this draft:", harness.Output(w => w.TranscriptText), StringComparison.Ordinal);
        Assert.All(_artifacts.Puts.Where(draft => draft.Kind == ChapterAudio.Kind), draft => Assert.Equal("draft-22k48", draft.Qualifier));
    }

    [Fact]
    public async Task Execute_PartToNarrate_NarratesOnlyThoseSlides()
    {
        var harness = await DeckHarnessAsync(w => w.Range = "slides 2-3");

        await harness.RunAsync(Token);

        Assert.Equal(2, _encoder.Requests.Count);
        var transcript = harness.Output(w => w.TranscriptText);
        Assert.Contains("Where we are", transcript, StringComparison.Ordinal);
        Assert.DoesNotContain("Fulfilment centre", transcript, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_PartOutsideTheDeck_FailsWithFCH8403()
    {
        var harness = await DeckHarnessAsync(w => w.Range = "slides 8-9");

        var error = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("slides 8, 9", error.Message, StringComparison.Ordinal);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.NarrationRangeOutside && issue.Severity == IssueSeverity.Error);
        Assert.Empty(_engines.Asked);
    }

    [Fact]
    public async Task Execute_AHubAndARequest_NarratesWhatItsAgentWritesWithNoStore()
    {
        var model = new ScriptedChatClient("# Who works where\n\nElena and Tom work in Zurich. Priya works in Management.");
        var harness = Harness(
            w =>
            {
                w.Mode = NarrationMode.AsWritten;
                w.Request = "A short briefing on who works where.";
            },
            model).WithInput(w => w.Hub, new HubValue { Agent = "Writer" });

        await harness.RunAsync(Token);

        Assert.Equal("answer.narration.mp3", harness.Output(w => w.Audio)!.Name);
        Assert.Contains("Elena and Tom work in Zurich.", string.Join(" ", Local.Requests.Select(request => request.Text)), StringComparison.Ordinal);
        var asked = model.Requests.Single().Messages.Last().Text!;
        Assert.Contains("A short briefing on who works where.", asked, StringComparison.Ordinal);
        Assert.Contains("to be read aloud", asked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_ADocumentAndAHub_NarratesTheDocumentAndAsksNoModel()
    {
        _stores.Files["Reports/report.md"] = Report;
        var model = new ScriptedChatClient();
        var harness = DocumentHarness(
            w =>
            {
                w.Mode = NarrationMode.AsWritten;
                w.Request = "Unused: the document is ready.";
            },
            model).WithInput(w => w.Hub, new HubValue { Agent = "Writer" });

        await harness.RunAsync(Token);

        Assert.Equal("report.narration.mp3", harness.Output(w => w.Audio)!.Name);
        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task Execute_NoInput_FailsWithFCH8401()
    {
        var harness = Harness();

        var error = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("nothing to narrate", error.Message, StringComparison.Ordinal);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.NarrationInputMissing);
    }

    [Fact]
    public async Task Execute_DeckAndDocument_FailsWithFCH8401()
    {
        var harness = await DeckHarnessAsync(w => w.Document = "Reports/report.md");

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.NarrationInputMissing);
    }

    [Fact]
    public async Task Execute_NoFfmpeg_FailsWithFCH8302BeforeAnyVoice()
    {
        _encoder.Status = new AudioEncoderStatus(false, null);
        var harness = await DeckHarnessAsync();

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.FfmpegMissing);
        Assert.Empty(_engines.Asked);
    }

    [Fact]
    public async Task Execute_NoMp3Encoder_FailsWithFCH8404()
    {
        _encoder.Status = new AudioEncoderStatus(true, null);
        var harness = await DeckHarnessAsync();

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.Mp3EncoderMissing);
    }

    [Fact]
    public async Task Execute_ConfidentialDeckWithAHostedVoice_FailsWithFCH8311()
    {
        _engines.Hosted = new FakeSpeechEngine("Hosted", isLocal: false);
        var harness = await DeckHarnessAsync(w => w.VoiceSource = new CredentialRef("Hosted"), Sensitivity.Confidential);

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.HostedVoiceConfidential);
        Assert.Empty(((FakeSpeechEngine)_engines.Hosted).Requests);
    }

    [Fact]
    public async Task Execute_UnkeptDeckWithAHostedVoice_CountsAsConfidential()
    {
        _engines.Hosted = new FakeSpeechEngine("Hosted", isLocal: false);
        var harness = await DeckHarnessAsync(w => w.VoiceSource = new CredentialRef("Hosted"), pieces: false);

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(harness.Traces, trace => trace.Message.Contains("treats the deck as Confidential", StringComparison.Ordinal));
        Assert.Empty(((FakeSpeechEngine)_engines.Hosted).Requests);
    }

    [Fact]
    public async Task Execute_Music_MixesTheJoinedVoiceInFinalRuns()
    {
        _stores.AddBytes("Music/calm.mp3", [.. "ID3"u8, 3, 0, 0, 0, 0, 0, 0]);
        var harness = await DeckHarnessAsync(w => w.Music = "Music/calm.mp3");

        await harness.RunAsync(Token);

        var mix = _encoder.Requests[^1];
        Assert.NotNull(mix.Music);
        Assert.Equal(-18, mix.Music.DuckDb);
        Assert.True(mix.Duration > TimeSpan.Zero);
        Assert.Equal(6, _encoder.Requests.Count);
    }

    [Fact]
    public async Task Execute_MusicFFmpegRefuses_WarnsWithFCH8309AndSavesTheVoice()
    {
        _encoder.RefuseMusic = true;
        _stores.AddBytes("Music/calm.mp3", [.. "ID3"u8, 3, 0, 0, 0, 0, 0, 0]);
        var harness = await DeckHarnessAsync(w => w.Music = "Music/calm.mp3");

        await harness.RunAsync(Token);

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.MusicUnreadable);
        Assert.Equal("steering-q3.narration.mp3", harness.Output(w => w.Audio)!.Name);
    }

    [Fact]
    public async Task Execute_DocumentAsWritten_CleansUpAndDescribesTheTable()
    {
        _stores.Files["Reports/report.md"] = Report;
        var harness = DocumentHarness(w => w.Mode = NarrationMode.AsWritten);

        await harness.RunAsync(Token);

        Assert.Equal("report.narration.mp3", harness.Output(w => w.Audio)!.Name);
        var said = string.Join(" ", Local.Requests.Select(request => request.Text));
        Assert.DoesNotContain("..........", said, StringComparison.Ordinal);
        Assert.DoesNotContain("| North |", said, StringComparison.Ordinal);
        Assert.Contains("South", said, StringComparison.Ordinal);
        Assert.Contains("visited 40 sites", said, StringComparison.Ordinal);
        Assert.Contains("Table 1, Visits by region, compares Visits by Region: South is highest at 18, and West lowest at 10.", said, StringComparison.Ordinal);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.NarrationDescribed);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.NarrationCleanedUp);
        var transcript = harness.Output(w => w.TranscriptText);
        Assert.StartsWith("# Field Service Report", transcript, StringComparison.Ordinal);
        Assert.Contains("· Findings", transcript, StringComparison.Ordinal);
        Assert.Contains("· Appendix B", transcript, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NarrationNotes_SkipEndWithAuthorAndUnknownLabels()
    {
        _stores.Files["Reports/report.md"] = Report;
        _stores.Files["Reports/notes.txt"] = """
            NARRATION
            Audience: New staff
            Author: Field Operations
            Skip: Appendix B, Glossary
            End with: Thanks for listening.
            Mood: upbeat
            """;
        var harness = DocumentHarness(w => w.NarrationNotes = "Reports/notes.txt");

        await harness.RunAsync(Token);

        var transcript = harness.Output(w => w.TranscriptText);
        Assert.DoesNotContain("Appendix B", transcript, StringComparison.Ordinal);
        Assert.Contains("By Field Operations", transcript, StringComparison.Ordinal);
        Assert.Equal("Thanks for listening.", Local.Requests[^1].Text);
        Assert.Contains(Utf16("Field Operations"), Id3(_artifacts.Bytes(harness.Output(w => w.Audio)!)), StringComparison.Ordinal);
        Assert.Equal(2, harness.Context.Reported.Count(issue => issue.Code == IssueCodes.NarrationNoteUnmatched));
    }

    [Fact]
    public async Task Execute_DocumentSummary_FitsTheTargetAndKeepsTheTranscript()
    {
        _stores.Files["Reports/report.md"] = Report;
        var harness = DocumentHarness(w =>
        {
            w.Mode = NarrationMode.Summary;
            w.TargetMinutes = 0.5;
            w.Transcript = true;
        });

        await harness.RunAsync(Token);

        var words = Local.Requests.Sum(request => NarrationSpeech.WordCount(request.Text));
        Assert.InRange(words, 10, 75);
        var transcriptFile = harness.Output(w => w.TranscriptFile)!;
        Assert.Equal("report.narration.transcript.md", transcriptFile.Name);
        Assert.Equal(harness.Output(w => w.TranscriptText), _artifacts.Text(transcriptFile));
    }

    [Fact]
    public async Task Execute_DocumentNarratedWithAnAssistant_UsesItsVersionAndFreezesIt()
    {
        _stores.Files["Reports/report.md"] = Report;
        var chat = new ScriptedChatClient(_ => "The team visited 40 sites this quarter.\n\nEvery site passed.");
        var harness = DocumentHarness(w => w.Agent = new AgentRef("Writer"), chat);

        await harness.RunAsync(Token);
        var asked = chat.Requests.Count;
        var again = DocumentHarness(w => w.Agent = new AgentRef("Writer"), chat);
        await again.RunAsync(Token);

        Assert.True(asked > 0);
        Assert.Equal(asked, chat.Requests.Count);
        Assert.Contains(Local.Requests, request => request.Text == "The team visited 40 sites this quarter.");
        Assert.Contains(_artifacts.Puts, draft => draft.Kind == "narration-narrated" && draft.Folder == ArtifactFolder.Inferences);
        Assert.Contains(again.Traces, trace => trace.Message == $"Assistant: 0 chapters written, {asked} reused from earlier runs.");
    }

    [Fact]
    public async Task Execute_SummaryWithAnAssistantAndAnAudience_SendsTheAudienceAndKeepsAnEmptyAnswerOut()
    {
        _stores.Files["Reports/report.md"] = Report;
        _stores.Files["Reports/notes.txt"] = "NARRATION\nAudience: " + new string('x', 120);
        var prompts = new List<string>();
        var chat = new ScriptedChatClient(prompt =>
        {
            prompts.Add(prompt);
            return "**   **"; // nothing left once marks are removed: the rules' version is used
        });
        var harness = DocumentHarness(w =>
        {
            w.Agent = new AgentRef("Writer");
            w.Mode = NarrationMode.Summary;
            w.NarrationNotes = "Reports/notes.txt";
        }, chat);

        await harness.RunAsync(Token);

        Assert.All(prompts, prompt => Assert.StartsWith("Audience: " + new string('x', 100) + "\n", prompt, StringComparison.Ordinal));
        Assert.NotEmpty(prompts);
        Assert.Contains(_artifacts.Puts, draft => draft.Kind == "narration-summary");
        Assert.Contains(Local.Requests, request => request.Text == "The field service team visited 40 sites in the third quarter.");
    }

    [Fact]
    public async Task Execute_AssistantAddsANumber_UsesTheRulesWithFCH8408()
    {
        _stores.Files["Reports/report.md"] = Report;
        var harness = DocumentHarness(w => w.Agent = new AgentRef("Writer"), new ScriptedChatClient(_ => "The team visited 55 sites."));

        await harness.RunAsync(Token);

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.NarrationNumberAdded);
        Assert.DoesNotContain(Local.Requests, request => request.Text.Contains("55", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_ConfidentialFloorWithAnAssistant_KeepsTheTextFromIt()
    {
        _stores.Files["Reports/report.md"] = Report;
        var chat = new ScriptedChatClient(_ => "Anything.");
        var harness = DocumentHarness(w =>
        {
            w.Agent = new AgentRef("Writer");
            w.Floor = Sensitivity.Confidential;
        }, chat);

        await harness.RunAsync(Token);

        Assert.Empty(chat.Requests);
        Assert.Contains(harness.Traces, trace => trace.Message.Contains("doesn't go to the assistant", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_ConfidentialStoreWithAnAssistant_KeepsTheTextFromIt()
    {
        _stores.Files["Reports/report.md"] = Report;
        _stores.Label = Sensitivity.Confidential;
        var chat = new ScriptedChatClient(_ => "Anything.");
        var harness = DocumentHarness(w => w.Agent = new AgentRef("Writer"), chat);

        await harness.RunAsync(Token);

        Assert.Empty(chat.Requests);
        Assert.All(_artifacts.Puts, draft => Assert.Equal(Sensitivity.Confidential, draft.Sensitivity));
    }

    [Fact]
    public async Task Execute_ConfidentialStepWithAHostedVoice_FailsWithFCH8311()
    {
        _engines.Hosted = new FakeSpeechEngine("Hosted", isLocal: false);
        var harness = await DeckHarnessAsync(w => w.VoiceSource = new CredentialRef("Hosted"), Sensitivity.Public);
        harness.Context.Sensitivity = Sensitivity.Confidential;

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.HostedVoiceConfidential);
        Assert.Empty(((FakeSpeechEngine)_engines.Hosted).Requests);
    }

    [Fact]
    public async Task Execute_DeckWithoutStoreReads_DoesNotAskTheStoresLabel()
    {
        _stores.Label = Sensitivity.Confidential;
        var harness = await DeckHarnessAsync(sensitivity: Sensitivity.Internal);

        await harness.RunAsync(Token);

        Assert.Contains(_artifacts.Puts, draft => draft.Sensitivity == Sensitivity.Internal);
        Assert.DoesNotContain(_artifacts.Puts, draft => draft.Sensitivity == Sensitivity.Confidential);
    }

    [Fact]
    public async Task Execute_DocumentPages_NarratesOnlyThoseAndWarnsOfMissingOnes()
    {
        _stores.Files["Reports/pages.txt"] = "[Page 1]\nThe first page talks about visits.\n[Page 2]\nThe second page talks about costs.\n[Page 3]\nThe third page talks about vans.";
        var harness = DocumentHarness(w =>
        {
            w.Document = "Reports/pages.txt";
            w.Range = "pages 2, 7";
        });

        await harness.RunAsync(Token);

        var said = string.Join(" ", Local.Requests.Select(request => request.Text));
        Assert.Contains("costs", said, StringComparison.Ordinal);
        Assert.DoesNotContain("visits", said, StringComparison.Ordinal);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.NarrationRangeOutside && issue.Severity == IssueSeverity.Warning && issue.Message.Contains("pages 7", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("slides 2")]
    [InlineData("chapters 2")]
    public async Task Execute_DocumentRangeBySlidesOrChapters_NarratesTheSecondChapter(string range)
    {
        _stores.Files["Reports/report.md"] = Report;
        var harness = DocumentHarness(w => w.Range = range);

        await harness.RunAsync(Token);

        Assert.Single(_encoder.Requests);
        Assert.Equal(range.StartsWith("slides", StringComparison.Ordinal), harness.Context.Reported.Any(issue => issue.Code == IssueCodes.NarrationRangeOutside && issue.Message.Contains("read as chapters", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Execute_FinalFarFromTheTarget_WarnsWithFCH8301()
    {
        _stores.Files["Reports/plain.txt"] = "This is a short note. It has two sentences.";
        var harness = DocumentHarness(w =>
        {
            w.Document = "Reports/plain.txt";
            w.Mode = NarrationMode.AsWritten;
            w.TargetMinutes = 30;
        });

        await harness.RunAsync(Token);

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.LengthMissed);
    }

    [Fact]
    public async Task Execute_DocumentWithoutHeadings_IsOneChapterWithFCH8409()
    {
        _stores.Files["Reports/plain.txt"] = "This is a short note. It has two sentences.";
        var harness = DocumentHarness(w => w.Document = "Reports/plain.txt");

        await harness.RunAsync(Token);

        Assert.Single(_encoder.Requests);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.NarrationNoHeadings);
    }

    [Fact]
    public async Task Execute_UnknownDocumentType_FailsWithFCH8402()
    {
        _stores.Files["Reports/page.html"] = "<p>Hello</p>";
        var harness = DocumentHarness(w => w.Document = "Reports/page.html");

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.NarrationDocumentUnreadable);
    }

    [Fact]
    public async Task Execute_Cancelled_Throws()
    {
        var harness = await DeckHarnessAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.RunAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Validate_RejectsBadValues()
    {
        var issues = WidgetValidator.Validate(new AudioNarrationWidget { Store = "Steering", Document = "a.rtf", NarrationNotes = "n.pdf", Music = "m.ogg", Range = "verses 1-2", TargetMinutes = 90, FileName = "a.mp4" }).ToList();

        Assert.Equal(["document", "narrationNotes", "targetMinutes", "music", "store", "range", "fileName"], issues.Select(issue => issue.Path));
        Assert.Empty(WidgetValidator.Validate(new AudioNarrationWidget { Store = "$store:Steering", Document = "r.pdf", NarrationNotes = "n.docx", Music = "m.mp3", Range = "pages 1–10", TargetMinutes = 6, FileName = "r.mp3" }));
    }

    [Fact]
    public void Family_NamesTheFileFromFileNameTheDocumentOrTheDeck()
    {
        Assert.Equal("x", new AudioNarrationWidget { FileName = "Out/x.mp3" }.Family(null));
        Assert.Equal("r.narration", new AudioNarrationWidget { Document = "Reports/r.pdf" }.Family(null));
        Assert.Equal("q3.narration", new AudioNarrationWidget().Family(new DeckPackage("S", string.Empty, "q3", DoodleDeck.Manifest())));
    }

    [Fact]
    public void Descriptor_DeclaresItsPortsRequirementsAndDraftProfile()
    {
        var descriptor = WidgetDescriptor.Create<AudioNarrationWidget>();

        Assert.Equal((AudioNarrationWidget.TypeId, "Shape"), (descriptor.TypeId, descriptor.Category));
        Assert.Equal([("ffmpeg", false), ("local-voice", true)], descriptor.Requirements.Select(requirement => (requirement.Component, requirement.Optional)));
        Assert.NotNull(descriptor.DraftProfile);
        Assert.Equal(["hub", "deck"], descriptor.Inputs.Select(port => port.Id));
        Assert.All(descriptor.Inputs, port => Assert.False(port.Required));
        Assert.Equal(["audio", "transcriptText", "transcriptFile"], descriptor.Outputs.Select(port => port.Id));
    }

    [Fact]
    public void Properties_RoundTrip() =>
        WidgetAssert.RoundTrips<AudioNarrationWidget>(w =>
        {
            w.Store = "$store:Reports";
            w.Document = "Reports/report.pdf";
            w.NarrationNotes = "Reports/notes.docx";
            w.Voice = VoiceGender.Male;
            w.VoiceSource = new CredentialRef("Speech");
            w.Mode = NarrationMode.Summary;
            w.Range = "pages 1-10";
            w.TargetMinutes = 6;
            w.Transcript = true;
            w.Music = "Music/calm.mp3";
            w.Agent = new AgentRef("Writer");
            w.FileName = "report.audio";
            w.Floor = Sensitivity.Internal;
        });

    private static string Id3(byte[] mp3)
    {
        Assert.Equal("ID3"u8.ToArray(), mp3[..3]);
        var size = (mp3[6] << 21) | (mp3[7] << 14) | (mp3[8] << 7) | mp3[9];
        return Encoding.Latin1.GetString(mp3, 0, size + 10);
    }

    private static string Utf16(string text) => Encoding.Latin1.GetString(Encoding.Unicode.GetBytes(text));

    private static int CountOf(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private async Task<WidgetTestHarness<AudioNarrationWidget>> DeckHarnessAsync(
        Action<AudioNarrationWidget>? configure = null, Sensitivity? sensitivity = null, DeckManifest? manifest = null, bool pieces = true)
    {
        var deck = await DoodleDeck.KeepAsync(_artifacts, manifest, sensitivity, pieces);
        return Harness(configure).WithInput(w => w.Deck, deck);
    }

    private WidgetTestHarness<AudioNarrationWidget> DocumentHarness(Action<AudioNarrationWidget>? configure = null, IChatClient? chat = null) =>
        Harness(
            w =>
            {
                w.Store = "$store:Reports";
                w.Document = "Reports/report.md";
                configure?.Invoke(w);
            },
            chat);

    private WidgetTestHarness<AudioNarrationWidget> Harness(Action<AudioNarrationWidget>? configure = null, IChatClient? chat = null)
    {
        var harness = new WidgetTestHarness<AudioNarrationWidget>(
            configure,
            collection =>
            {
                collection.AddSingleton<IDocumentStores>(_stores).AddSingleton<ISpeechEngines>(_engines).AddSingleton<IAudioEncoder>(_encoder)
                    .AddSingleton(new DocumentParserRegistry([new PlainTextDocumentParser()]))
                    .AddSingleton<IAssistantProvider>(new Assistants());
                if (chat is not null)
                {
                    collection.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => chat));
                }
            });
        harness.Context.Artifacts = _artifacts;
        harness.WithAgent(new AgentDefinition { Name = "Writer", Assistant = "Writer" });
        return harness;
    }

    private sealed class Assistants : IAssistantProvider
    {
        public Task<AssistantSettings> GetAsync(AssistantRef assistant, CancellationToken cancellationToken) =>
            Task.FromResult(new AssistantSettings { Credential = new CredentialRef("Local Ollama"), Model = "llama3.2" });
    }
}

/// <summary>An in-memory store that keeps the bytes of every file saved, for binary outputs such as an MP3.</summary>
internal sealed class ByteStores : IDocumentStores
{
    private readonly FakeDocumentStores _inner = new();

    public Dictionary<string, string> Files => _inner.Files;

    public Dictionary<string, byte[]> Saved { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void AddBytes(string path, byte[] content) => _inner.AddBytes(path, content);

    public Sensitivity? Label { get => _inner.Label; set => _inner.Label = value; }

    public Task<Sensitivity?> SensitivityAsync(string store, CancellationToken cancellationToken) => _inner.SensitivityAsync(store, cancellationToken);

    public Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken) => _inner.ListAsync(store, folder, cancellationToken);

    public Task<Stream> OpenReadAsync(string store, string path, CancellationToken cancellationToken) =>
        _inner.Files.ContainsKey(path) ? _inner.OpenReadAsync(store, path, cancellationToken) : throw new FileNotFoundException("missing", path);

    public async Task AddAsync(string store, string path, Stream content, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        Saved[path] = copy.ToArray();
        copy.Position = 0;
        await _inner.AddAsync(store, path, copy, cancellationToken);
    }
}
