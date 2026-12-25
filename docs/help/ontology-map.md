# The ontology map

An ontology tells NeuRail what your data means: which things it is about, what each column says, and how things belong
together. Chat reads it before it answers. You draw it; you never have to write YAML.

## What you see
- **A circle is a thing**, such as Employee or Invoice. One row of a table is one thing.
- **An arrow is a link.** Read it as a sentence: *Each Employee reports to one Employee, the Manager.*
- **A box is a source:** a database, or a folder in a store. Everything in it is read from there.
- A lock says a thing holds confidential details. A number says how many problems it has.
- A small **+** or **~** says something was added or changed since you saved.

## Solid, dashed, and what Chat uses
| The line | What it means |
|---|---|
| Solid | Confirmed. Chat uses it. |
| Dashed grey | A draft. Chat ignores it until you confirm it. |
| Dashed purple | NeuRail suggests it. |

Nothing reaches Chat until it is confirmed **and** saved. To give Chat the ontology, name it in a Data Table's **Ontology**
field, or link a **Data Map** into Chat's **Ontology** input.

Chat reads a thing only when its own table is linked: link the **Source** output of one Data Table per table, sheet or
file to Chat's **Tables** input. When a question needs a table that isn't linked, the answer says which one to link.

## What NeuRail knows by itself
You don't need an ontology to begin. Press **Ontology** on a Data Table's card: it shows each table or file the widget
reads as a circle, with its columns, their kinds and which are Confidential, and why. A column is Confidential when its
name or its values look personal, and it is then masked in every Data Table on that source. When the columns change,
NeuRail describes the table again and says what is different.

You can correct it there and press **Save**:
- give a table or a column another name, say what it holds, or confirm it. An ontology that reads the source follows it
  where it says nothing itself, and takes the names when you add the table to it;
- untick **It may be used** on a table's column nobody needs: no ontology, answer or joined table uses it;
- tick **Confidential** on a column NeuRail missed: it is masked everywhere from now on. A table you
  pinned before keeps what it showed: pin it again;
- untick it on one that isn't confidential after all. NeuRail asks why, and every workflow here shows the column from then
  on, also in a plain `SELECT`. What a query works out from it stays masked, and so does a pinned table.
  On SQL Server, write the table with its schema, such as `dbo.Employees`.

**When the source changes, what you said still counts.** A run reminds you to look through it, and the dialog lists what is
different. Save, or press **Keep it as it is**, and the reminder stops. A column that is gone is underlined in
the text and marked on the graph; remove its detail, or leave it for when the column comes back.

To tell Chat what your data means, make an ontology as below and name it in the widget's **Ontology** field. What
that ontology says counts before what you said here, except that a column you marked Confidential or turned off here stays so
there too. Its panel says what comes from the source: *hr-db says this may be shown: only test data.*

## Start
1. Open **Ontologies**, press **Add New**, then **Blank ontology**.
2. Press **Add a source** and pick a database or a store. NeuRail reads the names of the tables and columns, never the
   rows, and draws a draft of each table.
3. Click a circle. The panel says what NeuRail made of it. Correct what is wrong and press **Confirm**.
4. Press **Save**.

## Let the data help
Press **Check on data**. NeuRail reads up to 1,000 rows of each table and brings back counts, never the values. From a
table of at least 20 rows it suggests what the columns' names can't tell:

| It says | If you accept |
|---|---|
| *EmpID is different on all 60 rows: is it the ID?* | EmpID identifies the thing. |
| *Designation has 6 values across 60 rows: make it a thing?* | Designation becomes a circle, linked to where it came from. |
| *59 of 59 MgrID values are an EmpID: does an Employee link to an Employee?* | The link is drawn and confirmed. If EmpID isn't the ID yet, it becomes the ID. |

Each is dashed in purple on the graph with a **✓** and a **✗**, and listed in the panel. A suggestion is a guess from
counts, so read it before you accept it. One you dismiss doesn't come back. Confidential columns are never suggested.

## Say which detail is the ID
Click the thing, click the detail in the table, and tick **Identifies one …**. A link needs it: without an ID on the
thing it points at, nothing says which one a value means.

## Add a thing
Press **Add thing**, or double-click an empty place.
- **From a table or file:** what NeuRail found and isn't on the map yet.
- **From a column:** every different value becomes one thing. Take Designation out of Employees, and you can ask how many
  people each designation has. You can also drag a detail out of the panel onto the graph.
- **Blank:** a draft without data, to say what is missing. Links to it can't be confirmed until it has data.

Double-click a circle, or press **F2** on it, to rename it.

## Draw a link
1. Select the circle that holds the value, and drag the dot on its edge to the other circle. Clicking the dot and then the
   other circle works too.
2. Type the words in between, such as *reports to*.
3. Under **Matched on**, say which detail holds the value. NeuRail fills in a likely one.
4. Press **Check on data** to see how many rows find their match. It reads up to 1,000 rows per table and brings back counts.
5. Press **Confirm link**.

A thing can point at itself: drag the dot back onto the same circle. For *reports to*, set **The far end is called** to
*Manager*, and Chat knows what a manager is.

If the other table holds the value, NeuRail turns the link round and says so.

**From the keyboard:** choose a circle with Enter, press Tab to reach its dot, Enter to start, the arrow keys to choose the
other circle, Enter to finish. Esc stops.

## Get the rows together
Link a **Data Map**'s **Joined table** to a Calculate or a Spreadsheet Writer, or to nothing: the map then shows it as a result. It gives one row per thing, with
what its confirmed links find beside it, from any mix of databases and files. No model is asked.
- **One row per** says what each row is, such as *Employee*. Left empty, NeuRail takes the thing whose links reach the most.
- Columns from a link carry its name: *department_name*, *department_location_city*.
- A row whose link finds nothing stays, with empty cells. When two rows share an ID, none is picked, and the run says so.
- What is Confidential stays masked, also in the column that matches it on the other side. What such a match finds keeps
  its own mark: hide a diagnosis' title by marking the title Confidential too, not only its code.

**Photos and other files:** link a Data Source on a folder into the Data Map, or add the store as a source, and the folder
becomes a thing with one row per file. Its ID is the file's name without its ending, so employee 101 finds `101.jpg`. The
joined row holds the file's place, and in the widget's step it is a link that downloads it. Files in subfolders aren't read,
nor what is beyond the first 500 entries of a folder. CSV, Excel and database files aren't handed out, and nothing of a store
marked Confidential is.

## Ask what Chat would do
Type a question under **Try a question**, such as *who reports to Priya Shah?* What Chat would use stays in colour, with dots
along the links it may follow. The rest turns to outlines. The panel lists what it would read, what is masked and what isn't
used. A draft the question names is listed with **Confirm**, since Chat ignores it until then. Nothing runs, and no model is
asked. Esc ends it.

## Tell the map
**Tell the map**, under the graph, takes short sentences. Each becomes a proposal to apply or reject.
- *call cust_mstr Customer*
- *an employee reports to an employee*
- *EmpID identifies Employee*
- *EmpID is also called employee number*
- *make Designation a thing*

## A large map
- **F** on a circle, or the focus button in its panel, shows it with only what it is linked to. Esc shows all.
- The arrows in a box's corner collapse it into one tile. Double-click the tile to open it. When a map has more than 40
  things, large boxes start collapsed.
- The small map in the corner shows where you are; click it to go somewhere.

## What moves, and why
A draft pulses because it waits for you. A new thing grows out of the one it came from. Confirming fills a circle in. The dots of a
question run the way its links point. Nothing else moves by itself, and with more than twelve drafts they hold still too. If
your system is set to reduce motion, nothing moves at all.

## Take something back
- **Ctrl+Z** and **Ctrl+Shift+Z** step back and forward, fifty steps, also after you saved. Inside a text field they undo
  your typing there.
- **Delete** removes what is selected. Your data is never touched, and the message offers **Undo**.
- **✕** beside a draft link says it isn't one: the column becomes a plain detail again.
- **Reset to NeuRail's guess** puts back a detail, a thing, a link, a source or everything.

## Keep something private
Tick **Confidential** on a detail and its values are masked wherever NeuRail shows them. Untick it and NeuRail asks why, and
keeps your reason. NeuRail marks columns such as Salary by itself.

## The rest of the panel
- **YAML / JSON** is the same ontology as text. Edit either; the other follows.
- **Problems** lists what to look at, for what is selected.
