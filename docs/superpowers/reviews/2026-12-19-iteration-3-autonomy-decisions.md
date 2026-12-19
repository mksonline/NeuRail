# Iteration 3: decisions taken during the owner's autonomy run (from 2026-12-19)

On 2026-12-19 the owner said: carry on through M13.2 without questions, "Yes" to every recommendation. This file
lists every decision taken without them, so they can review it later. Each session appends its own section, newest
at the end, one line per decision: `milestone · decision · why · where (commit, file)`. Nothing here replaces
`docs/DECISIONS.md`: a decision that needs a DEC still gets one there.

Limits that stayed in force: no permission prompt is approved on the owner's behalf; no push, branch deletion,
force-push or history rewrite; no package added without the licence check in `docs/SECURITY.md`, and each one is
listed here; nothing bundled that needs the owner's OK by an existing rule (for example an OFL font, Q12) without a
line here saying so.

## Coordinating session (M12f–M12.2)
- M12 plan · Approved by the owner in chat ("Approve, build M12f"), with Core C1–C3 and P1–P5 as proposed · owner · `docs/superpowers/plans/2026-12-19-m12-plan.md`
- Sessions · M12f–M12.2 built in the coordinating session, one after another; M13 in a root session "Iteration 3: M13: …" with one session per sub-part, all waiting until M12.2 is committed, since M13.1 builds on the artifact workspace (M12.1) and the rendering model (M12.2) · owner's instruction; dependency order · this file

## M13 root (session "Iteration 3: M13", planning M13.1 and M13.2)
- Sessions · Started `it3-m13-1` ("Iteration 3: M13.1: Storyboard parser and Presentation deck") and `it3-m13-2` ("Iteration 3: M13.2: Doodle Video from the deck package"), fresh context, this folder, effort high; both read only and wait for "go" (M13.1 after M12.2 is committed, M13.2 after M13.1) · owner's instruction via the coordinating session · this file
- M13.1 plan · Approved under the autonomy instruction: §3 C1–C5, §8 sessions, §12 G1–G16 as proposed; brought up to date with the code and DEC numbers (M12's `ModelUsage` and `StepWhy`, DEC-091; `ReportIssue`, artifacts, overrides and the read-aware cache from M12.1; `NeuRail.Core.Rendering`, chart writer, chart geometry, PDF writer, `QualityProfile` from M12.2; the store-cache seam is `WorkflowRunner.cs:733`); M13.1 moves DEC-084–DEC-086 to Accepted · "Yes to every recommendation"; the plan predates M12–M12.2 · `docs/superpowers/plans/2026-12-19-m13.1-plan.md`
- M13.1 plan · One session builds M13.1a–c in order at effort high (the draft said medium for b and c) · one session per sub-part, as instructed; Core contracts in a · plan header, §8
- M13.1 G15 (new) · Every manifest element carries `bounds` (fractions of the slide); rebuilt diagrams list their boxes and arrows as elements; Keep images carry their asset and crop · M13.2 lays the board out like the slide and draws diagrams box by box; it falls back to its own layout without them · M13.1 plan §12
- M13.1 G16 (new) · The parser keeps every header field by label and knows SHOW, HIGHLIGHT, SPECIAL and SAY in SCENE blocks; SPECIAL values are read by M13.2's `VideoInstructions` in `NeuRail.Core.Storyboards` · the video storyboard's Length, Intro, Outro and SPECIAL values; M13.3 reuses the reader (rule of two) · M13.1 plan §12, M13.2 plan §3 C4
- M13.1 G10 · SVG images stay out of this iteration (ROADMAP) · M13.2's rasterizer (SkiaSharp) has no SVG reader, and another package (Svg.Skia) isn't worth it now · M13.1 plan §12
- M13.2 plan · Written and approved under the autonomy instruction: Core C1 `ISpeechEngine` with word timings, C2 `IVideoEncoder`, C3 doodle scene model and `IFrameRenderer`, C4 `VideoInstructions`, C5 FCH8301–FCH8316; §12 D1–D14; one DEC to be written by `it3-m13-2` with the next free number · iteration doc §6 named C1 and C2; C3 keeps fonts and rasterizing out of widgets (analyzers NR1001–NR1005) · `docs/superpowers/plans/2026-12-19-m13.2-plan.md`
- M13.2 local voice · **Flite** (CMU, BSD-style licence, with its `slt` and `rms` voices) is the default local voice: user-installed, never bundled, run through `ToolProcess` like FFmpeg (Q8, DEC-053), English only; its licence is confirmed from the exact source's `COPYING` at build. Piper, Kokoro and sherpa-onnx stacks depend on espeak-ng (GPL-3.0) for phonemes, so none can be a default without the owner · rule: no GPL or AGPL voice without the owner's OK; P11 · M13.2 plan §13
- M13.2 hosted fallback · The OpenAI-compatible `/audio/speech` endpoint through a vault credential; a base URL on a loopback host counts as local (any local speech server the user runs); Female and Male map to `nova` and `onyx` by default (workspace settings) · the iteration doc's fallback · M13.2 plan §5, §13
- M13.2 word timings · Estimated inside each measured clip (syllable-weighted, FCH8305) when the engine gives none, which is the case for Flite and the OpenAI speech API · HIGHLIGHT and captions need times; per-beat clips keep the error small · M13.2 plan §12 D3
- M13.2 package · SkiaSharp 3.x and `SkiaSharp.NativeAssets.Linux.NoDependencies` (MIT; Skia BSD-3-Clause), Infrastructure only; `it3-m13-2` checks the exact version's licence and records it in DECISIONS → Packages and here · on the allowed list (SECURITY §6); the iteration doc §10 named it as the candidate · M13.2 plan §13
- M13.2 fonts · No font is bundled (Q12): installed fonts, a `Media:FontFolders` option, FCH8310 when none is found · an OFL or other font in the Docker image needs the owner's OK · M13.2 plan §11, §13
- M13.2 no model · Doodle Video makes no model call: sentence-to-element matching and doodle choice are rule-based, recorded as inferences the user can correct · zero tokens (DEC-090); keeps drafts and finals identical in content (DEC-089) · M13.2 plan §4, §5
- M13.2 scope cuts · Deck input only, no plain .pptx (D5); no third-party icon set, 16 doodles drawn in code (D4); board wipe, no pan (D6); captions as SRT plus a soft track, not burned in (D7); music mixed at the join so scene segments never re-encode (R3.25) · each would add a package, assets or a renderer this run can't take without the owner · M13.2 plan §12, ROADMAP at build
- M13.2 render plan · `RenderPlan` lives in `Widgets/Media/Doodle`, not Core, until M13.3 needs it · rule of two · M13.2 plan §3
- Open for the owner · (1) a font in the Docker image (Q12 family); (2) an icon library (for example Tabler Icons, MIT) for SHOW doodles; (3) whether finals should default to a hosted voice, given Flite's quality; (4) the system voice (Windows SAPI, macOS `say`) is on the cut list · decisions above
