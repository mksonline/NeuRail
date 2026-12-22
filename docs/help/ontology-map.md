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

Nothing reaches Chat until it is confirmed **and** saved.

## Start
1. Open **Ontologies**, press **Add New**, then **Blank ontology**.
2. Press **Add a source** and pick a database or a store. NeuRail reads the names of the tables and columns, never the
   rows, and draws a draft of each table.
3. Click a circle. The panel says what NeuRail made of it. Correct what is wrong and press **Confirm**.
4. Press **Save**.

## Say which detail is the ID
Click the thing, click the detail in the table, and tick **Identifies one …**. A link needs it: without an ID on the
thing it points at, nothing says which one a value means.

## Add a thing
Press **Add thing**, or double-click an empty place.
- **From a table or file:** what NeuRail found and isn't on the map yet.
- **From a column:** every different value becomes one thing. Take Designation out of Employees, and you can ask how many
  people each designation has.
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
- **Tell the map**, under the graph, takes short sentences such as *call cust_mstr Customer*.
- **Try a question** shows which things and links a question would use, without asking a model.
