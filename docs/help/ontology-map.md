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

## What NeuRail knows by itself
You don't need an ontology to begin. Press **Ontology** on a Data Table's card: it shows each table or file the widget
reads as a circle, with its columns, their kinds and which are Confidential, and why. A column is Confidential when its
name or its values look personal, and it is then masked in every Data Table on that source. When the columns change,
NeuRail describes the table again and says what is different.

This picture is only to look at. To confirm things for Chat, or to show a column that isn't confidential after all, make
an ontology as below and name it in the widget's **Ontology** field.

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
