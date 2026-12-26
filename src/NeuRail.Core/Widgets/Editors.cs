namespace NeuRail.Core.Widgets;

/// <summary>
/// The built-in property editor keys. The editor is inferred from the property type; set
/// <see cref="PropertyAttribute.Editor"/> only to override it, for example with <see cref="MultilineText"/>.
/// </summary>
public static class Editors
{
    /// <summary>A single-line text box; inferred for <see cref="string"/>.</summary>
    public const string Text = "text";

    /// <summary>A multi-line text box for templates and long text.</summary>
    public const string MultilineText = "multiline-text";

    /// <summary>A number field; inferred for <see cref="int"/>, <see cref="long"/> and <see cref="double"/>.</summary>
    public const string Number = "number";

    /// <summary>An on/off switch; inferred for <see cref="bool"/>.</summary>
    public const string Toggle = "toggle";

    /// <summary>A drop-down list; inferred for enums.</summary>
    public const string Select = "select";

    /// <summary>A credential picker; inferred for <see cref="CredentialRef"/>.</summary>
    public const string Credential = "credential";

    /// <summary>
    /// A query box, inferred for <see cref="QueryText"/> (C4): multi-line text whose <c>{{item}}</c>, <c>{{index}}</c> and
    /// <c>$var:</c> become bound parameters, never pasted text.
    /// </summary>
    public const string Query = "query";

    /// <summary>A file picker; inferred for <see cref="FileRef"/>.</summary>
    public const string File = "file";

    /// <summary>A key/value table; inferred for dictionaries of strings.</summary>
    public const string KeyValue = "key-value";

    /// <summary>
    /// An Expression field for math and conditions, kept apart from text (R1.49, DEC-046): set it on a
    /// <see langword="string"/> property. It reads <c>$var:</c> names and step results, never <c>$api:</c> values.
    /// </summary>
    public const string Expression = "expression";

    /// <summary>
    /// A document store field that holds <c>$store:Name</c> (R1.40): set it on a <see langword="string"/> property, and
    /// keep the path inside the store in a separate property.
    /// </summary>
    public const string Store = "store";

    /// <summary>
    /// An ontology picker that holds <c>$onto:Name</c> (R2.21, DEC-069): set it on a <see langword="string"/> property. It
    /// offers the workspace's ontologies, creates one named after the project, and opens the Data Map.
    /// </summary>
    public const string Ontology = "ontology";

    /// <summary>An assistant picker, inferred for <see cref="AssistantRef"/> properties (R1.36).</summary>
    public const string Assistant = "assistant";

    /// <summary>
    /// A picker of the project's agents, inferred for <see cref="AgentRef"/> properties (R10.6, DEC-172): it offers the
    /// agents the project has, makes a new one and opens one to change it.
    /// </summary>
    public const string Agent = "agent";

    /// <summary>A tool picker, inferred for <see cref="ToolRef"/> properties (R1.37).</summary>
    public const string Tool = "tool";

    /// <summary>
    /// A list of tools, inferred for <c>IReadOnlyList&lt;ToolRef&gt;</c> properties (R7.6): the tools a model may call. A run
    /// started in the editor can then ask before a call (<see cref="IWidgetContext.RequestApprovalAsync"/>).
    /// </summary>
    public const string Tools = "tools";

    /// <summary>
    /// A path inside the document store chosen in the widget's <see cref="Store"/> field (R1.40): set it on a
    /// <see langword="string"/> property; the editor offers the store's files and folders.
    /// </summary>
    public const string Path = "path";

    /// <summary>
    /// The table or view of the widget's <see cref="Credential"/> field that it reads (DEC-132): set it on a
    /// <see langword="string"/> property. It is a text box; the key tells the editor what the widget reads.
    /// </summary>
    public const string Table = "table";

    /// <summary>
    /// The sheet of the workbook in the widget's <see cref="Path"/> field (DEC-132): set it on a <see langword="string"/>
    /// property. It is a text box; the key tells the editor what the widget reads.
    /// </summary>
    public const string Sheet = "sheet";

    /// <summary>A role picker for a string property that holds a role id (R1.52, <see cref="Roles.RoleCatalog"/>).</summary>
    public const string Role = "role";

    /// <summary>
    /// Sliders for the dials of the role chosen in the widget's <see cref="Role"/> property, for a key/value property
    /// that holds levels by dial id (R1.52).
    /// </summary>
    public const string RoleDials = "role-dials";

    /// <summary>
    /// Earlier versions of the widget's text, for a key/value property whose keys are version numbers from 1 (R1.52,
    /// Brief): at Save, the text of the widget's first <see cref="MultilineText"/> property becomes a new version when
    /// it differs from the latest one; the editor shows the current version number and can restore an earlier one.
    /// </summary>
    public const string Versions = "versions";

    /// <summary>
    /// The user's corrections of the widget's inferences (spec §7, DEC-093), inferred for an
    /// <c>IReadOnlyList&lt;Override&gt;</c> property: hidden on the card and edited from the Decisions view. Leave it out of
    /// operation keys: the engine keeps it out of the node's definition hash, so a correction keeps the frozen answers.
    /// </summary>
    public const string Overrides = "overrides";

    /// <summary>
    /// Rows of variables (R9.9, <see cref="Core.Variables.VariableRow"/>), inferred for an
    /// <c>IReadOnlyList&lt;VariableRow&gt;</c> property: a name, a type, where the value comes from, and the value.
    /// </summary>
    public const string Variables = "variables";
}
