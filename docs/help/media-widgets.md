# Presentation, Doodle Video and Audio Narration: user guide

> The owner's guide, copied from the claude.ai doc (tab *User guide*) on 2026-12-19. The widgets are planned for Iteration 3 (M13.1–M13.3) and not built yet. Exact rules: `docs/superpowers/specs/2026-12-19-media-widgets-design.md`.

## Overview

NeuRail turns your data and a storyboard into three outputs: a presentation, a doodle video and an audio narration. Each comes from its own widget, and the widgets chain together like any NeuRail workflow.

| Widget | You give it | It gives you |
|---|---|---|
| Presentation | Data files, a presentation storyboard, optional template, images and settings | A PowerPoint deck with charts, images and speaker notes, plus a deck package for the next widget |
| Doodle Video | The deck package, a few video settings, and optionally a video storyboard and music | A 16:9 MP4 whiteboard video with captions |
| Audio Narration | The deck package or any document, a voice and a mode | An MP3 with chapters, and optionally a transcript |

**You write the storyboard outside NeuRail.** Use any AI assistant, such as Claude or Gemini, with the template and prompt in this guide. NeuRail does not have a storyboard editor; it reads the storyboard you bring.

**Each widget checks its inputs before it builds.** Missing columns, unreadable formulas or unclear instructions show up as warnings in the Step Inspector. You fix the storyboard or the data and run again.

The agent and developer spec (`docs/superpowers/specs/2026-12-19-media-widgets-design.md`) defines the exact grammar, inference rules and hand-off formats behind this guide.

## How the widgets connect

You write the storyboard with an AI assistant. The Presentation widget builds the deck and a deck package, which the Doodle Video and Audio Narration widgets read. Audio Narration can also take any document on its own.

**Where the files go.** Each widget keeps the files it makes in the project's workspace and gives you links to them as outputs: Presentation's **Deck file** and **Handout file**, Doodle Video's **Video**, **Captions file** and **Render plan**, Audio Narration's **Audio** and **Transcript file**. Download a file from the Step Inspector (the **Download** button beside the output) or from the Artifacts view. To put files in a document store, link them to a **Save to Store** widget: it saves every file linked to its **Files** input in the store and folder you pick, keeps a deck and its handout under one name, and never overwrites a file unless you say so. It refuses a file labelled higher than the store, such as a Confidential deck for an Internal store. Each widget's **File name** setting names its files; by default the name comes from the deck or document. Workflows from before this change open with a Save to Store added beside each widget, set to the old store and place.

## The example used in this guide

Every example in this guide comes from one realistic job: a **quarterly steering committee update for an order-platform modernization program**. It needs a 10-slide deck, a 4-minute doodle video for staff who missed the meeting, and an MP3 of the same story.

**Data: two workbooks**

| Short name | File | Sheets | What makes it tricky |
|---|---|---|---|
| Sales | Sales_Ops_2026.xlsx | Orders, Regions | Revenue has sub-columns (Revenue › Actual, Revenue › Target); Margin % is a formula |
| Budget | Program_Budget_2026.xlsx | Budget, Milestones | Actual and Variance are formulas; one formula links to another workbook |

**Images**

- The company logo
- A photo of the new fulfilment centre
- Three architecture views exported as PNG: Context view, Integration view, Deployment view

**What the slides cover**

- Title
- Agenda
- Revenue by quarter, actual against target (bar chart, one workbook)
- Revenue share by region (pie chart)
- Orders by region and channel (pivot table)
- Program spend against budget (two workbooks combined)
- Context view, simplified
- Integration view, built up step by step
- Milestones and next steps
- Decisions needed and close

The sections that follow show how each of these slides is written in the storyboard.

## Writing the storyboard with an AI assistant

The fastest way to a good storyboard is to let an AI assistant draft it from your data and notes, then correct it yourself. The assistant does the structure; you check the facts and the message.

- Open Claude, Gemini or another assistant you are allowed to use with this data.
- Upload your workbooks, images and any notes or documents about the topic.
- Paste the prompt below, filling in the parts in square brackets.
- Read the draft. Fix any number, name or message that is wrong. Check every DATA line points at a real sheet and column.
- Save it as a Word document or text file and link it to the Presentation widget.

**Copy-paste prompt**

```
You are helping me write a presentation storyboard for NeuRail.
Follow the NeuRail storyboard format exactly (pasted below).

About the presentation:
- Purpose: [e.g. quarterly steering committee update]
- Audience: [e.g. executives, non-technical]
- Number of slides: [e.g. 10]
- Tone: [formal / conversational]
- The one thing the audience must remember: [message]

Rules:
- Use only facts and numbers from the files I uploaded. Never invent data.
- For every chart, name the source, sheet and exact column headers.
  Write sub-columns with ›, for example Revenue › Actual.
- When two workbooks are combined, give the MATCH ON column.
- Write SAY lines as natural spoken sentences, 40–80 words per slide.
- Break complex slides (architecture, processes) into BEATS.
- List anything you could not find or are unsure of under OPEN ITEMS
  at the end, instead of guessing.

NeuRail storyboard format:
[paste the blank template from the Presentation storyboard template section]
```

The OPEN ITEMS list matters: it is where the assistant tells you what it guessed. Resolve each one before running the widget.

## Presentation storyboard template

A presentation storyboard has two parts: a **header** written once, then **one block per slide**. Labels are written in capitals with a colon, one per line. Only the fields marked required must be filled; the widget infers the rest.

**The header**

```
PRESENTATION
Title: Order Platform Modernization – Q3 Update
Audience: Steering committee, non-technical
Tone: Formal
Slides: 10
Key message: The program is on track and needs one funding decision.

SOURCES
Sales  = Sales_Ops_2026.xlsx
Budget = Program_Budget_2026.xlsx

IMAGES
logo        = company_logo.png
warehouse   = fulfilment_centre.jpg
context     = context_view.png
integration = integration_view.png
```

SOURCES gives each workbook a short name, so slides never repeat file names. IMAGES does the same for pictures. Images can also be pasted into the Word storyboard with their short name as the caption.

**The slide block**

| Field | Required? | What to write | Example |
|---|---|---|---|
| SLIDE | Yes | Number and a short name | SLIDE 3 – Revenue vs target |
| LAYOUT | Recommended | One of: Title, Agenda, Bullets, Chart, Chart + points, Two charts, Table, Image, Image + points, Diagram, Section, Closing | Chart + points |
| KEY MESSAGE | Recommended | The one sentence this slide must land; becomes the headline and drives what is highlighted | Q3 beat target by 12%. |
| CONTENT | Optional | The points that appear on the slide, one per line starting with a dash | - Q3 best quarter so far |
| CHART | For charts | Chart type and what it compares, in plain words | Bar chart of Revenue › Actual and Revenue › Target by Quarter |
| DATA | For charts | Source › Sheet, then the columns used. Sub-columns use › | Sales › Orders: Quarter, Revenue › Actual, Revenue › Target |
| MATCH ON | When combining sources | The column both sources share | Quarter |
| IMAGE | For pictures | Short name, position (left, right, full, background) and Keep or Redraw | warehouse, right, Keep |
| SIMPLIFY | For diagrams | How far to reduce a complex picture | Up to 6 boxes; focus on the order flow |
| NOTES | Yes | The speaker notes: SAY for a single passage, or BEAT blocks for step-by-step slides (see Speaker notes) | SAY: Revenue grew every quarter… |
| VIDEO | Optional | Hints only the doodle video uses: SHOW, HIGHLIGHT, SPECIAL | SHOW: a rising arrow over Q3 |

**Blank template**

```
PRESENTATION
Title:
Audience:
Tone:
Slides:
Key message:

SOURCES
[short name] = [file name]

IMAGES
[short name] = [file name]

SLIDE [n] – [short name]
LAYOUT:
KEY MESSAGE:
CONTENT:
- [point]
CHART:
DATA: [Source] › [Sheet]: [column], [column]
MATCH ON:
IMAGE: [short name], [position], [Keep / Redraw]
SIMPLIFY:
NOTES:
SAY:
VIDEO:
SHOW:
HIGHLIGHT:
SPECIAL:
```

Delete any line a slide does not use.

**Presentation widget settings**

Besides the storyboard and data, the Presentation widget card has a few settings. Only the first two are required.

| Setting | Required? | Choices | Default |
|---|---|---|---|
| Data | Yes | One or more Excel or CSV files, matching the SOURCES short names | – |
| Storyboard | Yes | The Word or text file you wrote | – |
| Template | Optional | Your company .potx or .pptx, or one of the built-in styles | Clean corporate style |
| Images | Optional | The files named under IMAGES, if not pasted into the storyboard | None |
| Logo | Optional | Shown on every slide unless the template already has one | None |

Audience, tone and slide count come from the storyboard header. The widget chooses colours from the template, chart styling, number formats, fonts and spacing, and keeps on-slide text short.

## Speaker notes

The NOTES field becomes the slide’s speaker notes in PowerPoint and the narration of the doodle video and audio. Write it the way the presenter would say it out loud.

**Simple slides: one SAY passage**

```
NOTES:
SAY: Revenue grew every quarter this year. Q3 stands out – it beat target
by twelve percent, mostly thanks to the new online channel.
```

**Busy slides: BEAT blocks**

When a slide has several parts to explain (a chart and an image, several bullets, the boxes of a diagram), split the notes into beats. Each beat names one part of the slide and what is said while it appears.

```
NOTES:
BEAT 1
ON: chart
SAY: Revenue grew every quarter this year.
BEAT 2
ON: chart › Q3
SAY: Q3 is the standout – twelve percent above target.
HIGHLIGHT: twelve percent
BEAT 3
ON: warehouse
SAY: Most of that growth came through the new fulfilment centre.
```

**What ON can point at**

| Write | It means |
|---|---|
| chart | The whole chart on the slide (chart 1, chart 2 when there are two) |
| chart › Q3 | One bar, slice, point or row of that chart |
| point 2 | The second line of CONTENT |
| warehouse | The image with that short name |
| box › API Gateway | A box in a diagram, by its label |
| arrow › Portal → API Gateway | A connection in a diagram |
| title | The slide headline |

In PowerPoint, each beat also becomes one click of the slide’s animation, so a live presenter’s clicks match the video.

**How the widget treats your notes**

- SAY text is kept as written. The widget only fixes typos and turns symbols into spoken words, for example “$1.2M” becomes “1.2 million dollars” in the narration.
- If NOTES is empty, the widget writes notes from the key message, the content and the chart’s data, in the tone set in the header.
- If a beat has no ON line, the widget points it at the slide part its words describe.
- If a number in SAY does not match the data, the widget keeps your words and flags the mismatch in the Step Inspector.

## Examples for common slide types

Each example below is a complete slide block from the steering committee deck. Copy the one closest to your slide and change the details.

Names and numbers in these examples are illustrative.

**Bar chart with sub-columns (slide 3)**

```
SLIDE 3 – Revenue vs target
LAYOUT: Chart + points
KEY MESSAGE: Q3 beat target by 12%.
CHART: Bar chart comparing Revenue › Actual with Revenue › Target for each Quarter.
DATA: Sales › Orders: Quarter, Revenue › Actual, Revenue › Target
CONTENT:
- Every quarter grew on the last
- Online channel drove the Q3 jump
NOTES:
SAY: Revenue grew every quarter this year. Q3 stands out – twelve percent
above target – and most of that came from the online channel.
VIDEO:
HIGHLIGHT: twelve percent
```

**Pie chart with grouping (slide 4)**

```
SLIDE 4 – Revenue by region
LAYOUT: Chart
KEY MESSAGE: Two regions bring in over half of revenue.
CHART: Pie chart of total Revenue › Actual by Region. Show the top 5 regions;
group the rest as Other.
DATA: Sales › Orders: Region, Revenue › Actual
NOTES:
SAY: Ontario and Quebec together bring in more than half of our revenue.
```

**Pivot table (slide 5)**

```
SLIDE 5 – Orders by region and channel
LAYOUT: Table
KEY MESSAGE: Online orders now lead in every region but one.
CHART: Pivot table. Rows: Region. Columns: Channel. Values: sum of Orders.
Add row and column totals. Highlight the largest value in each row.
DATA: Sales › Orders: Region, Channel, Orders
NOTES:
SAY: Online is now the biggest channel almost everywhere. The one exception
is the Atlantic region, where stores still lead.
```

**Two workbooks combined (slide 6)**

```
SLIDE 6 – Spend vs budget
LAYOUT: Chart + points
KEY MESSAGE: Spend is 4% under budget, with integration the only overrun.
CHART: Clustered bar chart of Planned and Actual spend by Workstream.
Add Variance as labels on the bars.
DATA: Budget › Budget: Workstream, Planned, Actual, Variance
CONTENT:
- Total spend 4% under plan
- Integration 9% over – vendor change
NOTES:
BEAT 1
ON: chart
SAY: Overall we have spent four percent less than planned.
BEAT 2
ON: chart › Integration
SAY: Integration is the one workstream over budget, because we changed vendors.
```

Actual and Variance are formulas. Open the workbook in Excel, let it recalculate, and save it before you upload, so the calculated values are stored in the file.

To compare figures from both workbooks on one chart, add a MATCH ON line, for example `DATA: Sales › Orders: Quarter, Revenue › Actual` and `Budget › Budget: Quarter, Planned`, with `MATCH ON: Quarter`.

**Architecture view, simplified (slide 7)**

```
SLIDE 7 – Context view
LAYOUT: Diagram
KEY MESSAGE: The new platform sits between customers and the ERP.
IMAGE: context, Redraw
SIMPLIFY: Up to 6 boxes. Platform in the centre, users and external systems
around it. No protocol names.
NOTES:
SAY: Here is the big picture. Customers and stores talk to one new order
platform, which talks to our ERP and our delivery partners.
```

The widget redraws the view as a clean diagram built from PowerPoint shapes. Diagram reading isn't available yet: for now Redraw keeps the picture as it is, the Step Inspector says so (FCH8208), and BEAT lines on its boxes reveal the picture. Use `IMAGE: context, Keep` instead to show the original picture as it is, for example in an appendix.

**Architecture view, step by step (slide 8)**

```
SLIDE 8 – How an order flows
LAYOUT: Diagram
KEY MESSAGE: Orders now reach the ERP automatically, in seconds.
IMAGE: integration, Redraw
SIMPLIFY: Up to 5 boxes along the order flow only.
NOTES:
BEAT 1
ON: box › Customer Portal
SAY: It starts when a customer places an order on the portal.
BEAT 2
ON: arrow › Customer Portal → API Gateway
SAY: The order goes through the API gateway, which checks it and routes it.
BEAT 3
ON: box › Order Service
SAY: The order service confirms stock and payment.
BEAT 4
ON: box › ERP
SAY: Finally it lands in the ERP – automatically, with nobody re-typing it.
HIGHLIGHT: automatically
```

The box names in ON must match labels in the architecture view. Ask your AI assistant to list the labels it can see, and use those.

**Image with points (slide 9)**

```
SLIDE 9 – Milestones and next steps
LAYOUT: Image + points
KEY MESSAGE: The fulfilment centre opens in March.
IMAGE: warehouse, left, Keep
CONTENT:
- Fulfilment centre opens in March
- Phase 2 integration starts in April
- Retire the legacy order system in June
NOTES:
BEAT 1
ON: warehouse
SAY: This is our new fulfilment centre, opening in March.
BEAT 2
ON: point 2
SAY: In April we start phase two of the integration.
BEAT 3
ON: point 3
SAY: And by June the legacy order system is switched off for good.
```

## Doodle Video widget

Link the Presentation widget’s output to the Doodle Video widget, choose a voice, and run it. The slides, speaker notes, beats and VIDEO hints are already in the deck package, so most videos need nothing else.

**What you set**

| Setting | Required? | Choices | Default |
|---|---|---|---|
| Deck | Yes | Linked from the Presentation widget | – |
| Voice | Yes | Male or Female | – |
| Voice source | Optional | Local (the server's own voices on Windows and macOS, Flite on Linux), or an OpenAI-compatible speech credential | Local |
| Background music | Optional | An MP3, WAV or M4A file in the store, up to 50 MB | None |
| Video storyboard | Optional | A text or Word file that changes the video only (below) | None |
| Captions | Optional | On or Off | On |
| Length | Optional | A target in minutes | Natural pace |
| File name | Optional | The video’s name, without a folder | The deck’s name with `.doodle.mp4` |

The widget chooses the rest: the drawing style, the hand, colours taken from the deck’s theme, the exact voice, speaking pace, music volume under the voice, and transitions. Every video is 16:9, 1080p.

**How slides become doodles**

- **Text** is hand-lettered, one CONTENT point at a time, as it is spoken.
- **Bar, line and pie charts** are redrawn as sketches with the same numbers. Bars or slices grow in the order the narration mentions them.
- **Pivot tables** are too dense to draw. The video shows the cells the key message is about, or a simple bar chart of the totals.
- **Images** fade in as they are (images marked Redraw too, for now).
- **SHOW** picks one of 16 built-in doodles by its words (growth, check, people, parcel, clock, money, warning and others), or writes the phrase in a box.
- **HIGHLIGHT** words are underlined in the theme’s accent colour, or circled when they are a number, at the moment the narrator says them.

**The video storyboard (optional)**

Use a video storyboard when the video should differ from the deck: an opening hook, a slide to skip, or a scene that exists only in the video. It refers to slides by number and only lists what changes.

```
VIDEO
Length: about 4 minutes
Intro: A 10-second hook – "What if every order reached the ERP in seconds?"
Outro: Thank-you card with the logo

SLIDE 3
SHOW: The bars grow one by one, then a big arrow points at Q3.
SPECIAL: Slow down

SLIDE 5
SPECIAL: Skip in video

SCENE after SLIDE 8 – Why it matters
SAY: For customers, this means faster delivery and fewer mistakes.
SHOW: A happy customer holding a parcel, a clock showing "2 days".
```

**Special instructions**

| Write | What happens |
|---|---|
| Skip in video | The slide stays in the deck but is left out of the video |
| Slow down | The narrator speaks more slowly on this slide |
| Pause after | A short silent pause before the next slide |
| Hold 3 seconds | The finished drawing stays on screen for 3 seconds |
| Say it like this: … | How to pronounce a name, for example “Say it like this: Deloitte = deh-LOY-t” |
| No music | Music is muted for this slide |

**What the server needs**

- **FFmpeg** with an H.264 and the AAC encoder, installed by whoever runs the server (the Environment page shows it). Without it the run stops before any voice is made.
- **A local voice**: the Windows voices (System.Speech) or macOS voices on those servers, Flite on Linux; the Environment page’s Local voice row names it. Without one, choose an OpenAI-compatible speech credential as the Voice source. A Confidential deck never goes to a hosted voice.
- **An installed font** (TrueType or OpenType): the deck theme’s font when it is installed, otherwise a common one such as Arial or DejaVu Sans. Letters are traced stroke by stroke as the voice speaks.

**Preview, draft and final**

- *Preview plan* shows the scenes and the script with estimated timings, in seconds. Nothing is voiced or saved.
- A *draft* makes a small 540p video of a sample of scenes, with a DRAFT badge, simpler drawing, no music and a short card for each scene it leaves out. It is saved with `.draft` in its name.
- *Render final* makes the full 1080p video, its captions (`.srt`, also inside the video) and its render plan (`.plan.json`). Each scene and each spoken sentence is kept, so after a change only the changed scenes are voiced and drawn again.

**Which instruction wins**

When instructions disagree, the widget follows the first that applies:

- The video storyboard
- VIDEO hints in the presentation storyboard
- The speaker notes and beats
- The widget’s own choices

## Audio Narration widget

The Audio Narration widget makes an MP3 from either the Presentation widget’s deck or any document. Choose a voice and it runs; the mode decides how closely it follows the text. The MP3 has a chapter marker for each slide or document heading, so a podcast or audiobook player can jump between them.

**What you set**

| Setting | Required? | Choices | Default |
|---|---|---|---|
| Deck (input) or Document | One of the two | Link the Presentation widget’s Deck output, or pick a PDF, Word, PowerPoint, text, Markdown or saved web page (.html) file | – |
| Store | Optional | The store with the document, notes and music | The deck’s store |
| Voice | Optional | Female or Male | Female |
| Voice source | Optional | Empty for the voice on the server (system voices, or Flite on Linux), or an OpenAI-compatible speech credential | The server’s voice |
| Mode | Optional | As written, Narrated or Summary (below) | Narrated |
| Part to narrate | Optional | Slides, pages or chapters, for example “pages 1–10”, “slides 3-6” or “chapters 2, 4” | Everything |
| Target minutes | Optional | A length in minutes; Summary is sized to it, and every mode speaks up to 10 % faster or slower to come near it | Natural pace |
| Transcript | Optional | On keeps a `.transcript.md` beside the MP3, in the workspace | Off |
| Narration notes | Optional | A NARRATION notes file (below) | None |
| Music | Optional | An MP3, WAV or M4A file in the store, played quietly under the voice | None |
| Assistant | Optional | A saved assistant that rewrites or condenses a document (below) | None: rules only, offline |
| File name | Optional | The MP3’s name, without a folder | The deck’s or document’s name with `.narration.mp3` |

The widget has three outputs: **Audio**, a link to the MP3 kept in the workspace; **Transcript**, the whole narration as text with each chapter’s start time, which you can link to another widget even when the Transcript setting is off; and **Transcript file**, a link to the `.transcript.md` when the Transcript setting is on. Link Audio and Transcript file to Save to Store to put them in a store.

**Modes**

- **As written** reads the text almost word for word, like an audiobook. From a deck, it reads the speaker notes exactly.
- **Narrated** turns the text into natural speech. From a deck, it reads the speaker notes, starts with a short spoken introduction (the deck’s title and key message) and says “Next: …” where the topic changes. From a document, it turns brackets into spoken asides, says what an abbreviation stands for the first time it is defined, and splits very long sentences.
- **Summary** gives a shorter spoken overview, sized to the target length: each chapter’s opening sentence first, then the sentences with figures and conclusions. Without a target it is about a fifth of the text.

**What the widget does for you**

- Leaves out page numbers, running headers and footers, the table of contents, footnote markers and web addresses. The Issues tab says what was left out.
- Describes a table in one or two sentences (the highest and lowest values, and the trend when the rows are years, quarters or months) instead of reading every number.
- Describes a picture by its caption or description, and skips pictures without one.
- Says that a code example or formula is shown, and in which language, instead of reading symbols. With an assistant, it can explain what the code does.
- Spells out initialisms (“A W S”) but says words such as NASA as words; money, percentages and quarters are said in full, as in Doodle Video.
- Adds a chapter marker for each slide or document heading. A document without headings becomes one chapter.

**The assistant (optional)**

Without an assistant everything runs by rules on the server. With one, Narrated rewrites each document chapter for listening and Summary condenses it. The assistant’s answers are kept, so a rerun says exactly the same words until the chapter or the assistant changes. If its version mentions a number the chapter doesn’t, the rules’ version is used instead. A document from a Confidential store (or with a Confidential Sensitivity floor) never goes to the assistant. Decks don’t use the assistant: their speaker notes are already written for speech.

**Narration notes (optional)**

For documents, a short notes file can steer the narration. It uses the same style of labels:

```
NARRATION
Audience: New staff
Author: Field Operations
Language: en-GB
Skip: Appendix B, Legal notice
Say it like this: Deloitte = deh-LOY-t
End with: The three actions everyone should take this week.
```

Skip leaves out every chapter whose title contains one of the names. Author goes into the MP3’s tags. Language picks the voice (otherwise the deck’s language, or English).

**What the server needs**

- **FFmpeg** with an MP3 encoder (the LAME encoder, libmp3lame), installed by whoever runs the server (the Environment page shows it). Without it the run stops before any voice is made.
- **A local voice**: the Windows voices (System.Speech) or macOS voices on those servers, Flite on Linux; the Environment page’s Local voice row names it. Without one, choose an OpenAI-compatible speech credential as the Voice source. A Confidential deck or document never goes to a hosted voice.

**Preview, draft and final**

- *Preview plan* shows the transcript with estimated chapter times. Nothing is voiced or saved.
- A *draft* narrates a sample of chapters at a lower quality (22 kHz) with the local voice and no music, and lists the chapters it left out at the end of the transcript. It is saved with `.draft` in its name.
- *Render final* makes the full MP3 with its chapters, tags and music. Each spoken line and each chapter is kept, so after a change only the changed chapters are voiced and encoded again, and the chapters are joined without re-encoding.
