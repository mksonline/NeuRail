# Draft and final runs: fast, cheap previews while building

- **Status:** proposed design, 2026-12-19 (owner's brief in chat: while developing, render audio and video at low quality
  and only a sample, 10–30 %, to save time and tokens; publishing switches to the quality the user chose). DEC-086,
  Proposed. Part of the standing rule DEC-087 (development fast, helpful and cheap; audited in M15).
- **Built in:** M12.2 (run modes, sampling and estimates in the engine and the editor; Repeat Until and Document Writer
  as first users), then each media widget's draft profile in M13.1–M13.3.
- **Fits with:** the artifact workspace (DEC-085): draft and final artifacts never mix, and everything that doesn't
  depend on quality is shared between them.

## 1. Principles
1. **Draft is for checking, final is for delivering.** A draft answers "is this what I expect?" in seconds; a final is
   what people receive.
2. **Same content, cheaper pixels and sound.** A draft changes how things are rendered, never what is said or shown: the
   storyboard, data, facts, notes, decisions and order are the final ones. Approving a draft means approving the final.
3. **Plan once, render twice.** Each media widget works in two stages: *plan* (parse, facts, notes, diagram reading,
   scene and beat plan) and *render* (voice, frames, encoding, documents). Plan artifacts are shared by draft and final;
   only render artifacts carry the quality. Going final costs only the render.
4. **A draft can't be mistaken for a final.** Draft files are marked in their names, inside the file and in the UI, and
   don't go to the user's store unless asked.

## 2. Run modes
| Mode | When it applies | What it does |
|---|---|---|
| **Plan preview** | the *Preview plan* button | plan stage only: storyboard outline, scene strip from SVG previews, script with estimated timings; no voice, no encoding |
| **Draft** | Run from the editor, by default once a workflow has a media widget | plan stage as final; render stage with each widget's draft profile; sampling (§3) |
| **Final** | *Render final* in the editor or from a draft in Executions; scheduled, triggered and API runs; a project used as a widget inside a final run; templates when used | the quality set on each widget; whole content |

- The editor's run button shows the mode: `▶ Run · Draft 20 % Smart ▾`, with *Render final* beside it. A preference
  "Always run final" turns drafts off for people who don't want them.
- Final is automatic wherever a person isn't watching (schedule, trigger, API) or the result is delivered (publish,
  template), so a draft setting can never leak into a delivery.
- *Render final* after a good draft runs in the background and reuses every plan artifact; the editor stays usable.

## 3. Sampling
The sample is a share of the scenes (video), chapters (audio) or slides (decks), never cut mid-sentence.

| Strategy | Picks | Good for |
|---|---|---|
| **Smart** (default) | the intro, one of each kind of scene (title, chart, pivot, diagram, image, bullets), scenes with warnings or low-confidence decisions, and scenes changed since the last draft, up to the share | "is it right overall?" |
| Start | the first N % | pacing of the opening |
| Spread | every k-th scene | rhythm across the whole piece |
| Selected | scenes or slides picked in the Artifacts or Decisions view ("render slide 8 only") | checking one fix |
| Changed only | only scenes whose inputs changed since the last draft | iteration after a correction |

- Shares: 10, 20, 30, 50 % or Full. A sampled video joins its scenes with a short card ("slide 3 of 10 · 2 skipped"), so
  the viewer knows what's missing; a sampled MP3 says nothing extra but its chapters keep their real names.
- Sampled scenes keep their real timing plan, so a draft's pacing is the final's pacing.

## 4. Draft profiles (defaults; workspace settings, overridable per project)
| Widget | Final (the user's choice on the widget) | Draft profile | Saves |
|---|---|---|---|
| Doodle Video | 1920×1080, 30 fps, chosen voice | 960×540, 15 fps, fewer strokes per drawing (simplified paths), fast local voice, no music mix until final, burned-in "DRAFT · 20 %" badge | encode time ~8×, voice cost to zero with a local voice |
| Audio Narration | MP3 44.1 kHz 128 kbps, chosen voice | 22 kHz mono 64 kbps, fast local voice, ID3 comment "draft" | voice cost to zero, time ~3× |
| Presentation | handout PDF, Redraw diagrams | no handout; Redraw images kept as pictures with a "will be redrawn" label unless the slide is sampled for a diagram check | vision calls, PDF time |
| Document Writer | formats chosen | Markdown only unless asked | rendering time |
| Repeat Until | max rounds set | one round | model calls per run |

**Models in drafts.** Text that will be delivered (notes, shortened text, diagram readings) is written by the final model
even in a draft, because changing the model would change what was approved, and these calls are cheap next to voice and
video; they are frozen artifacts (DEC-085), so a draft run pays for them once. A *cheap draft model* can be chosen
per project, with a warning that the final may read differently; then the final run regenerates those texts.
**Zero-token draft:** with no model allowed, model steps use frozen answers where they exist and placeholders where they
don't, which still checks structure, data and timing.

## 5. Artifacts and names
- The render quality is part of a render artifact's operation key and appears as its qualifier:
  `beat-03-2--voice--draft--1c2d3e4f.mp3`, `deck--video--draft-20-smart--…mp4`. Plan artifacts carry no quality.
- Deliverables from a draft stay in the artifact area. *Save draft to store* writes them with `.draft` in the family
  name (`steering-q3.doodle.draft.mp4`), so a draft never takes a final's name.
- The Artifacts view filters Draft and Final; a Final artifact lists the draft it was approved from.

## 6. Estimates before running
Check shows the cost of each mode before anything runs, from the plan (scene count, words, minutes) and past runs:
```
Final           ~10 min render · voice 4,100 words (cloud: ~$0.40) · model ~18k tokens
Draft 20 % Smart  ~45 s render · local voice · model ~2k tokens (rest frozen)
Plan preview      ~3 s · no voice · no tokens
```
The terminal's first line names the mode: `▶ run 57 · DRAFT · 20 % Smart · 540p15 · local voice`.

## 7. Contracts (additive; confirmed in M12.2's plan)
- Core: `RunMode` (`PlanPreview`, `Draft`, `Final`), `SampleOptions` (share, strategy, selection); `RunInfo.Mode` and
  `RunInfo.Sample`; `RunOptions` carries them; a widget reads them through `context.Run`. Media widgets get a small
  `QualityProfile` record (draft and final values per setting) and a base helper that picks the sample.
- Engine: final for schedule, trigger, API and template runs, whatever the request says; the mode is part of the step
  cache key only for render-stage steps.
- Web: run endpoint takes mode and sample; Check returns an estimate per mode; workspace and project settings hold the
  draft profiles; the editor's run button and *Render final*.

## 8. Safety
Final runs ignore draft options from a request; the API can't ask for a draft that saves to a user's store under a
final name; drafts of Confidential content follow the same rules as finals (local voice and models only).
