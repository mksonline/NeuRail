# Storyboard widget

## What the Storyboard widget does

The Storyboard widget turns your content into an **ordered list of scenes** shaped for one kind of output: a deck or report, a narration, or a video. You link a Source, a Guide and a Prompt to it, and it picks the skill from the output it feeds.

The storyboard is a plan, not a finished product. It feeds the widget that makes the final output: Document Writer for reports, presentations and books, or the audio and video generators for narration, videos, doodle lessons and cinematic pieces.

**One storyboard makes one kind of output.** For a deck and a video from the same content, use two Storyboard widgets on the same inputs (see Making more than one output, below).

**The Storyboard widget does not:**

- style titles, apply templates or pick fonts, voices or music (the output widgets do that)
- invent facts, characters or chapters that are not in your inputs
- retype numbers for charts: it tells Document Writer which Source data to chart, so the chart always matches the data
- pause for approval: there is no review step, so you improve the result by changing the inputs and running again (see the last section)

## The inputs

The Storyboard widget has three inputs, all arriving through links, and one setting on the card: the skill.

| Input | What it is | How it gets there | Required |
| --- | --- | --- | --- |
| Source | The data: tables, files and documents the facts come from | Linked from a Data Source, Data Table or Text widget | Yes |
| Guide | What you want made: the requirement, or the content laid out, such as a slide-by-slide outline or a video script | Linked from a Text widget or a Word document in a Document Store | No, but recommended |
| Prompt | Extra context for this run: audience, length, tone, focus, what to leave out | Written in a Prompt widget and linked in | No, but recommended |
| Skill | The kind of output: Documentation, Narration, Simple Video, Doodle or Cinematic | Picked automatically from the linked output; you can change it on the card | Yes |

**How the three inputs work together.** The Guide sets the structure, the Source supplies the facts, and the Prompt adjusts tone and focus. If they disagree, for example the Guide asks for a revenue chart and the Source has no revenue data, the storyboard flags it in the Step Inspector instead of guessing.

## Choosing a skill

The skill is picked for you from the output widget the storyboard feeds. Change it only when the output can take more than one kind, such as a video generator that can make a simple video, a doodle or a cinematic piece.

| Skill | Choose it for | One scene is | Each scene holds | Feeds |
| --- | --- | --- | --- | --- |
| Documentation | Reports, presentations, books, guides | A slide or a section | Title, bullets or body text, a chart spec naming the Source columns to chart, speaker notes | Document Writer |
| Narration | MP3 audio: narrated articles, audiobooks, lessons without visuals | A titled passage | Title, paragraphs, the speaker if there is more than one | Audio generator |
| Simple Video | Podcasts, YouTube explainers, talking-head or slideshow videos | A segment | Narration, the host speaking, what is on screen | Video generator |
| Doodle | Doodle lessons and narrated whiteboard videos | One idea | Narration, what to draw, the order the drawing appears | Doodle and video generators |
| Cinematic | Movies, trailers, cut scenes | A shot | Background and setting, characters present, action, dialogue, camera, mood | Video generator |

Every scene also carries its order, a title and references back to the Source and Guide passages it came from. The three video skills also produce a **cast and setting sheet**, so characters, places and drawing style stay the same in every scene.

**If you are unsure:**

- Will people read it? Choose **Documentation**.
- Will people only listen? Choose **Narration**.
- Will people watch someone explain something? Choose **Simple Video**, or **Doodle** if the ideas are easier to draw than to film.
- Does it tell a story with characters and action? Choose **Cinematic**.

## Making more than one output

For a deck and a video from the same content, choose **Add storyboard for another output** on the Storyboard card. It adds a second Storyboard widget already linked to the same Source, Guide and Prompt; you link it to the new output and the skill is picked for you.

The Source is read and indexed once and shared by both storyboards, and each re-run only redoes what changed.

## Writing the guide

The Guide tells the storyboard what you want made. It can be a short requirement (“a 12-slide deck for the steering committee”) or the content itself, laid out the way you want it.

**A guide written for the same kind of output is followed exactly.** A 12-slide outline going into a Documentation storyboard gives 12 slides in that order, and an 8-scene script going into a Cinematic storyboard gives those 8 scenes.

**A guide written for another kind of output is used as a reference.** The storyboard keeps the content and drops what only that other medium needs. For example, a video script going into a Documentation storyboard:

- keeps what is said: dialogue becomes plain prose (“Payments retry up to 3 times, then stop to prevent double charges”)
- drops staging: backgrounds, camera directions, music and sound

**What a good guide contains, by skill:**

- **Documentation:** one heading per slide or section, its key points, and any chart you want with the question it answers (“Chart: revenue by quarter, from the Sales table”).
- **Narration:** titles and the paragraphs under them, in reading order.
- **Simple Video and Doodle:** one heading per segment or idea, what is said, and what should be on screen or drawn.
- **Cinematic:** each scene’s background, the characters present, what happens, and the dialogue.

## Preparing the source

The storyboard can only be as accurate as its Source. Put the facts in the Source and the shape of the output in the Guide.

- **Point at the right documents.** From a Document Store, choose only the files that belong to this piece. Ten focused files beat a whole folder.
- **Keep data next to its meaning.** A table or a list of numbers should sit under a heading or have column names that say what it shows, so the storyboard can name it in a chart spec.
- **Remove what you don’t want covered.** Old drafts, legal footers and repeated boilerplate can end up in scenes if you leave them in.
- **Describe characters and speakers in the Guide, once.** For Narration and the video skills, list each one with a line about them, for example `Maya: senior engineer, calm, explains with analogies`.
- **Mind sensitive content.** Confidential stores only go to local models and assistants, so the run may use a smaller local model.

## Writing the prompt

A good prompt is two to five sentences that answer four questions: **who** is it for, **how long** should it be, **what tone**, and **what to focus on or leave out**. Write it in a Prompt widget and link that widget to the Storyboard widget; leave the facts in the Source and the structure in the Guide.

**Tips**

- Give a length the skill can use: number of pages or slides for Documentation, minutes for audio and video, number of scenes if you know it.
- Name the audience and what they already know: “new hires with no payments background”.
- Say what matters most: “spend most of the time on the retry flow”.
- Say what to skip: “no pricing, no internal team names”.
- Use variables for values you change often, for example `$var:MaxMinutes`.
- Don’t ask for fonts, templates, voices or music here. Set those in the output widget.

**Example prompts**

| Skill | Example prompt |
| --- | --- |
| Documentation | A 12-slide deck for the steering committee. Lead with the decision needed, then the three options and their costs. Formal tone; no technical detail beyond one slide. |
| Narration | A 6-minute audio summary for staff to hear on their commute. Friendly and plain; one narrator; end with the three actions people should take. |
| Simple Video | A 10-minute YouTube podcast with two hosts, Maya and Arjun from the source. Maya asks, Arjun answers; one analogy per topic; a 30-second recap at the end. |
| Doodle | A 5-minute doodle lesson for beginners. One idea per scene, each easy to draw as a simple sketch; build from the customer’s view to the system’s view. |
| Cinematic | A 90-second trailer for the story in the source. Open on the storm, reveal the lighthouse keeper, end on the line “Someone is still out there.” Tense, fast cuts. |

## What you get, and what comes next

The widget outputs the scenes in order, numbered from 1, in the shape its skill sets (see Choosing a skill), and previews them on the canvas. Each scene carries a reference back to the Source and Guide passages it came from, so you can check where a point came from.

A typical flow is a straight line:

1. **Inputs**: a Source (Data Source, Data Table or Text), a Guide (Text or a Word document from a store) and a Prompt widget, all linked to the Storyboard widget.
2. **Storyboard**: the skill is picked from the output it feeds; ordered scenes come out.
3. **Output widget**: Document Writer for Documentation; the audio generator for Narration; the video generator for Simple Video, Doodle and Cinematic.
4. **Deliver**: download, save to the workspace or add to a store.

**Set these in the output widget, not the storyboard:** the document or slide template, title styling and cover pages, fonts and colours, voices and speaking speed, music, resolution, subtitles and transitions.

## Improving the result

There is no review step, so you improve a storyboard by changing one input and running again. Change one thing at a time so you can see what made the difference.

| What you see | Change this |
| --- | --- |
| Too many or too few scenes | Lay out the scenes in the Guide, or add a length or scene count to the Prompt |
| Scenes in the wrong order | Add or fix headings in the Guide |
| A topic is missing | Check it is in the Source; then name it in the Guide or the Prompt |
| Unwanted content appears | Remove it from the Source, or add “leave out …” to the Prompt |
| Scenes feel like the wrong kind of output | Check the skill; for example Documentation gives slides, not shots |
| The Guide was not followed slide for slide | Check the Guide is written for the same kind of output as the skill |
| Wrong tone or level | Name the audience and tone in the Prompt |
| Characters or speakers are mixed up | Describe each one once at the top of the Guide |
| A chart is missing or wrong | Name the chart and its Source table in the Guide; check the Step Inspector for a flagged mismatch |
| Facts don’t match the Source | Narrow the Source to the right files; check the scene’s source reference |

**Save what works.** When a source, skill and prompt combination gives a good storyboard, keep the Prompt widget as it is, or save the workflow as a template, so you can reuse it.
