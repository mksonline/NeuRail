# Instructions for the assistant that drafts a NeuRail storyboard

Upload this file to Claude, Gemini or another assistant together with your workbooks, pictures and notes, then ask:
"Draft a presentation storyboard for [purpose] following these instructions." The full guide is `media-widgets.md`.

## What to write
- Plain text in the format below: labels in capitals with a colon, one per line; one block per slide.
- Use only facts and numbers from the uploaded files. Never invent data. List anything unsure under `OPEN ITEMS` at the
  end: NeuRail stops on an OPEN ITEMS list until it is resolved.
- `DATA` names a SOURCES short name, the sheet, then the exact column headers: `Sales › Orders: Quarter, Revenue › Actual`.
  Write a header under a merged header with `›`. Quote a header with a comma: `"Cost, net"`. One DATA line per source;
  give `MATCH ON: <column>` when a slide combines two sources.
- `KEY MESSAGE` becomes the slide's headline: at most 12 words. `CONTENT`: at most 5 points of 12 words each. Longer text
  is shortened with a warning.
- `CHART` says the kind and what it compares in plain words: bar, column, line, pie, donut, waterfall, clustered bars or
  pivot table, "by <column>", "top 5". Without CHART, NeuRail picks one from the data.
- Pictures are `.png` or `.jpg`, named under IMAGES or pasted into the Word file with the short name as the caption.
  `IMAGE: <short name>, <left|right|full|background>, <Keep|Redraw>`. Redraw pictures are kept as they are for now.
- `NOTES` holds the speaker notes: `SAY:` for one passage, or `BEAT n` blocks with `ON:` and `SAY:` for a slide revealed
  step by step. ON names a part of the same slide: `title`, `chart`, `chart › Q3` (a category of the chart), `point 2`
  (up to the number of CONTENT points), an image's short name, or `box › <label>` on a Redraw diagram. Anything else stops
  the run. Write 40–80 spoken words per slide, with numbers the data shows.
- `Language:` in the header (such as `en-CA`) sets the notes' language; spoken numbers are written out for English.

## Blank template
```
PRESENTATION
Title:
Audience:
Tone:
Language:
Slides:
Key message:

SOURCES
[short name] = [file name]

IMAGES
[short name] = [file name]

SLIDE [n] – [short name]
LAYOUT: [Title | Agenda | Bullets | Chart | Chart + points | Two charts | Table | Image | Image + points | Diagram | Section | Closing]
KEY MESSAGE:
CONTENT:
- [point]
CHART:
DATA: [Source] › [Sheet]: [column], [column]
MATCH ON:
IMAGE: [short name], [position], [Keep / Redraw]
NOTES:
SAY:
BEAT 1
ON:
SAY:
VIDEO:
SHOW:
HIGHLIGHT:
SPECIAL:

OPEN ITEMS
- [anything you could not find]
```

Delete any line a slide doesn't use, and the OPEN ITEMS list once it is resolved.
