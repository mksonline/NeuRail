namespace NeuRail.Core.Validation;

/// <summary>
/// The issue codes NeuRail reports. <c>docs/WORKFLOW_FORMAT.md</c> §5 is the reference; every code there has a
/// test that produces it.
/// </summary>
public static class IssueCodes
{
    /// <summary>FCH1001: the file isn't valid JSON.</summary>
    public const string InvalidJson = "FCH1001";

    /// <summary>FCH1002: the file isn't a NeuRail project (<c>format</c> missing or different).</summary>
    public const string NotANeuRailFile = "FCH1002";

    /// <summary>FCH1003: the file's <c>formatVersion</c> is newer than this app supports.</summary>
    public const string UnsupportedFormatVersion = "FCH1003";

    /// <summary>FCH1004: the file is too large or nested too deeply.</summary>
    public const string TooLargeOrTooDeep = "FCH1004";

    /// <summary>FCH2001: a required field is missing or empty.</summary>
    public const string RequiredFieldMissing = "FCH2001";

    /// <summary>FCH2002: two workflows, or two widgets in one workflow, share an id.</summary>
    public const string DuplicateId = "FCH2002";

    /// <summary>FCH2003: an id breaks the id rules.</summary>
    public const string InvalidId = "FCH2003";

    /// <summary>FCH2004: a link end isn't in <c>widgetId.portId</c> form.</summary>
    public const string InvalidLink = "FCH2004";

    /// <summary>FCH2005: a link refers to a widget that isn't in the workflow.</summary>
    public const string LinkToUnknownWidget = "FCH2005";

    /// <summary>FCH2006: a field the format doesn't define; it is ignored.</summary>
    public const string UnknownField = "FCH2006";

    /// <summary>FCH2007: a field has the wrong JSON type or is out of bounds.</summary>
    public const string InvalidFieldValue = "FCH2007";

    /// <summary>FCH2008: a frame's owner or one of its widgets isn't a widget of the workflow (DEC-074).</summary>
    public const string FrameWidgetUnknown = "FCH2008";

    /// <summary>
    /// FCH2009: frames overlap: a widget is in two frames, a frame's owner is inside a frame (frames don't nest), or one
    /// widget owns two frames (DEC-074).
    /// </summary>
    public const string FrameOverlap = "FCH2009";

    /// <summary>FCH2010: two Variables widgets of a workflow set the same variable when the run starts (DEC-074, DEC-169).</summary>
    public const string DuplicateRunInput = "FCH2010";

    /// <summary>FCH3001: a widget type this installation doesn't have.</summary>
    public const string UnknownWidgetType = "FCH3001";

    /// <summary>FCH3002: a property the widget doesn't declare; it is ignored.</summary>
    public const string UnknownProperty = "FCH3002";

    /// <summary>FCH3003: a property value has the wrong type or is out of range.</summary>
    public const string InvalidPropertyValue = "FCH3003";

    /// <summary>FCH3004: a required property is missing or empty.</summary>
    public const string RequiredPropertyMissing = "FCH3004";

    /// <summary>
    /// FCH3005: information when a workflow is read: a widget of an older version was migrated, such as a file widget
    /// whose Store and Save as became a Save to Store step (DEC-099); export again to save the new version.
    /// </summary>
    public const string WidgetMigrated = "FCH3005";

    /// <summary>FCH3006: a template placeholder has no value.</summary>
    public const string PlaceholderWithoutValue = "FCH3006";

    /// <summary>FCH3007: an Expression field can't be read (R1.49); on a run it is an error, and so is a failed evaluation.</summary>
    public const string InvalidExpression = "FCH3007";

    /// <summary>FCH3008: a property that doesn't send its value to a server refers to an API key (<c>$api:</c>, R1.39).</summary>
    public const string ApiKeyNotAllowedHere = "FCH3008";

    /// <summary>
    /// FCH3009: a Data Table statement isn't a single read-only <c>SELECT</c> (R2.10, M11). Replaced in M11.2 by
    /// QueryGuard's specific codes (FCH7401–FCH7499); kept so the code is never reused.
    /// </summary>
    [Obsolete("Replaced by QueryGuard's FCH74xx codes (M11.2); never raised.")]
    public const string SqlNotAllowed = "FCH3009";

    /// <summary>FCH3010: a Calculate formula, join or group can't be read or evaluated; the message names the formula and the column (R2.12).</summary>
    public const string InvalidFormula = "FCH3010";

    /// <summary>
    /// FCH3011: a property value looks like a secret, such as an API key pasted into a field (DEC-109): a warning at
    /// Check, and an error that refuses an export. The message names the widget and the property, never the value.
    /// </summary>
    public const string SecretInProperty = "FCH3011";

    /// <summary>
    /// FCH3012: a warning: a widget was saved by a newer version of its type than this server has (R4.17), so settings
    /// the newer version added may be unknown here and are reported on their own. Update NeuRail or the widget's package.
    /// </summary>
    public const string WidgetNewerVersion = "FCH3012";

    /// <summary>FCH4001: a link refers to a port the widget doesn't have.</summary>
    public const string UnknownPort = "FCH4001";

    /// <summary>FCH4002: a link starts at an input or ends at an output.</summary>
    public const string WrongLinkDirection = "FCH4002";

    /// <summary>FCH4003: a link joins ports whose data types differ and have no converter.</summary>
    public const string IncompatibleDataTypes = "FCH4003";

    /// <summary>FCH4004: more than one link goes into an input that takes a single value.</summary>
    public const string TooManyLinks = "FCH4004";

    /// <summary>FCH4005: links form a cycle.</summary>
    public const string Cycle = "FCH4005";

    /// <summary>FCH4006: a required input isn't linked; a warning while editing and importing, an error on run.</summary>
    public const string RequiredInputNotLinked = "FCH4006";

    /// <summary>FCH4007: the workflow has more widgets than a run allows.</summary>
    public const string TooManyWidgets = "FCH4007";

    /// <summary>FCH4008: a source of an input set to "If a source fails: continue" failed; the widget ran without it (runs only). Also an item of a For Each, or a lead's helper, that failed while its owner went on (DEC-145).</summary>
    public const string SourceFailedContinued = "FCH4008";

    /// <summary>
    /// FCH4009: a frame has more items than a run allows, or its items would run more widgets than a run allows, or
    /// a lead gave its helpers more tasks than that (runs only, DEC-074, DEC-145).
    /// </summary>
    public const string TooManyItems = "FCH4009";

    /// <summary>
    /// FCH4010: a frame's links don't fit it: its owner can't run a frame, a widget outside reads a widget inside other
    /// than through the owner's results, or a link into the owner from inside isn't its result input (DEC-074). In a
    /// lead's frame also a widget that can't be a helper, no helper or too many, and links that a helper lacks or must not have (DEC-145).
    /// </summary>
    public const string InvalidFrame = "FCH4010";

    /// <summary>FCH5001: a credential the workflow names doesn't exist in this workspace (an error on a run).</summary>
    public const string CredentialNotFound = "FCH5001";

    /// <summary>FCH5002: a file the workflow names doesn't exist in this workspace (an error on a run).</summary>
    public const string FileNotFound = "FCH5002";

    /// <summary>FCH5003: an assistant the workflow names doesn't exist in this workspace (an error on a run).</summary>
    public const string AssistantNotFound = "FCH5003";

    /// <summary>FCH5004: a variable the workflow refers to (<c>$var:</c>) doesn't exist and no step sets it (an error on a run).</summary>
    public const string VariableNotFound = "FCH5004";

    /// <summary>FCH5005: an API key the workflow refers to (<c>$api:</c>) doesn't exist in this workspace (an error on a run).</summary>
    public const string ApiKeyNotFound = "FCH5005";

    /// <summary>FCH5006: an API key was refused for a step: its target host isn't one the key is bound to, or the key reached a usage limit (runs only, R1.51).</summary>
    public const string ApiKeyRefused = "FCH5006";

    /// <summary>FCH5007: the project's Configuration doesn't allow a credential, assistant or store the workflow uses (an error on a run).</summary>
    public const string NotAllowedInProject = "FCH5007";

    /// <summary>FCH5008: a widget needs an external component (<see cref="Widgets.RequiresAttribute"/>) that this server lacks; its branch is skipped (runs only, R1.54).</summary>
    public const string RequirementMissing = "FCH5008";

    /// <summary>FCH5009: content from a Confidential document store would reach an external model or host (an error on a run, R1.55).</summary>
    public const string ConfidentialToExternal = "FCH5009";

    /// <summary>FCH5010: the workflow runs a tool this project hasn't confirmed yet, or whose script changed since (runs only, DEC-033).</summary>
    public const string ToolNotConfirmed = "FCH5010";

    /// <summary>FCH5011: the workflow runs a tool, but the administrator hasn't turned tools on (runs only, DEC-033).</summary>
    public const string ToolsDisabled = "FCH5011";

    /// <summary>FCH5012: a tool the workflow names doesn't exist in this workspace (an error on a run).</summary>
    public const string ToolNotFound = "FCH5012";

    /// <summary>FCH5013: a document store the workflow refers to (<c>$store:</c>) doesn't exist in this workspace (an error on a run).</summary>
    public const string StoreNotFound = "FCH5013";

    /// <summary>FCH5014: an ontology the workflow refers to (<c>$onto:</c>) doesn't exist in this workspace (an error on a run).</summary>
    public const string OntologyNotFound = "FCH5014";

    /// <summary>
    /// FCH5015: Save to Store was asked to put a file into a store whose label is lower than the file's (runs only,
    /// DEC-099): a Confidential deck into an Internal store, or an Internal one into a Public store.
    /// </summary>
    public const string FileAboveStoreLabel = "FCH5015";

    /// <summary>FCH5016: an agent a widget names isn't an agent of the project, or the agent names no assistant (an error on a run, R10.6).</summary>
    public const string AgentNotFound = "FCH5016";

    /// <summary>FCH6001: a recommendation after a step: it took long.</summary>
    public const string SlowStep = "FCH6001";

    /// <summary>FCH6002: a recommendation after a step: an output is empty.</summary>
    public const string EmptyOutput = "FCH6002";

    /// <summary>FCH6003: a recommendation after a step: an output only repeats its input.</summary>
    public const string OutputRepeatsInput = "FCH6003";

    /// <summary>
    /// FCH6004: a recommendation after a step: a table whose cells cite their sources, such as Extract's, has empty
    /// values, because the source didn't give them (R2.11). The message counts them.
    /// </summary>
    public const string EmptyCitedValues = "FCH6004";

    /// <summary>
    /// FCH6005: a recommendation after a step: a table built from input tables, such as Calculate's, has empty values
    /// in the columns it added, because a cell they use is empty (DEC-075). The message counts them.
    /// </summary>
    public const string EmptyResults = "FCH6005";

    /// <summary>
    /// FCH6006: a warning after a step: a correction of yours no longer applies, because the input behind it changed or
    /// the decision is gone (spec §7, DEC-093). It isn't applied; re-attach it or drop it in Decisions.
    /// </summary>
    public const string StaleCorrection = "FCH6006";

    /// <summary>
    /// FCH6007: an error from a step: you rejected a guess ("don't guess here") and its input hasn't changed, so the run
    /// stops until the input is fixed or the rejection is dropped in Decisions (spec §7, DEC-093).
    /// </summary>
    public const string RejectedGuess = "FCH6007";

    /// <summary>
    /// FCH6008: a warning after a step: a loop used up its budget. A repeat (Repeat Until) ran out of rounds or tokens
    /// before its stop condition was met and gives the round it would return anyway (DEC-094); an agent ran out of steps
    /// or tokens and answers from what it found (DEC-140). Runs only.
    /// </summary>
    public const string RoundsUsedUp = "FCH6008";

    /// <summary>
    /// FCH6009: a warning after a step: Document left something out of the document: raw HTML, an image, or a link
    /// that isn't http, https or mailto; or text the PDF's standard fonts can't show (runs only, DEC-094).
    /// </summary>
    public const string ContentLeftOut = "FCH6009";

    /// <summary>
    /// FCH6010: a linked file is gone (cleared or swept from the workspace) or wasn't made in this project's workflow, so
    /// Save to Store can't read it (runs only, DEC-099).
    /// </summary>
    public const string FileLinkBroken = "FCH6010";

    /// <summary>
    /// FCH6011: a widget made a file but the workspace couldn't keep it: it is over the artifact size cap or the run's
    /// budget, or it looked like a secret (runs only, DEC-099).
    /// </summary>
    public const string FileNotKept = "FCH6011";

    /// <summary>
    /// FCH6012: a widget failed without a code of its own (runs only, R4.15): its message says what happened. Also what
    /// a failure reads as in a run stored before failures carried codes.
    /// </summary>
    public const string WidgetFailure = "FCH6012";

    /// <summary>FCH6013: a widget didn't finish within the time limit of a step (runs only, R4.15).</summary>
    public const string WidgetTimedOut = "FCH6013";

    /// <summary>
    /// FCH6014: a warning after a step: cells of an Excel sheet were read as empty because they hold an error or a formula
    /// with no saved value; it names the cells, never what is in them (runs only, DEC-129).
    /// </summary>
    public const string CellsWithoutValue = "FCH6014";

    /// <summary>FCH8001: an error: the storyboard still has an OPEN ITEMS list from the AI assistant's draft (M13.1) (runs only).</summary>
    public const string StoryboardOpenItems = "FCH8001";

    /// <summary>FCH8002: an error: a storyboard line can't be read: a SLIDE, SCENE, BEAT, DATA, ON, IMAGE, SOURCES or IMAGES line in the wrong form (the message gives the line) (runs only).</summary>
    public const string StoryboardSyntax = "FCH8002";

    /// <summary>FCH8003: an error: Presentation has no storyboard, or both a storyboard file and linked storyboard text (runs only).</summary>
    public const string StoryboardMissing = "FCH8003";

    /// <summary>FCH8004: a warning: a storyboard label NeuRail doesn't know, or text outside any label; it is kept as context (runs only).</summary>
    public const string StoryboardUnknownLabel = "FCH8004";

    /// <summary>FCH8005: a warning: slide numbers with gaps or duplicates; document order is kept (runs only).</summary>
    public const string StoryboardNumbering = "FCH8005";

    /// <summary>FCH8006: a warning: the header's Slides differs from the number of slide blocks (runs only).</summary>
    public const string StoryboardSlideCount = "FCH8006";

    /// <summary>FCH8101: an error: a DATA line uses a source short name that isn't under SOURCES (runs only).</summary>
    public const string SourceMissing = "FCH8101";

    /// <summary>FCH8102: an error: a SOURCES file, or an IMAGES file, isn't in the widget's folder (runs only).</summary>
    public const string SourceFileMissing = "FCH8102";

    /// <summary>FCH8103: an error: no reasonable column match for a DATA column; the message lists the sheet's real headers (runs only).</summary>
    public const string ColumnMissing = "FCH8103";

    /// <summary>FCH8104: an error: a formula cell has no calculated value (typically a link to another workbook); the message names the sheet and cell (runs only).</summary>
    public const string FormulaUncached = "FCH8104";

    /// <summary>FCH8105: a warning: a DATA column was matched to a header by similarity (runs only).</summary>
    public const string ColumnFuzzy = "FCH8105";

    /// <summary>FCH8106: a warning: two sources were joined on their one shared column without MATCH ON (runs only).</summary>
    public const string JoinInferred = "FCH8106";

    /// <summary>FCH8107: a warning: join keys found in one source only (runs only).</summary>
    public const string JoinUnmatched = "FCH8107";

    /// <summary>FCH8108: a warning: Total, Subtotal or Grand total rows were left out of a table (runs only).</summary>
    public const string TotalsExcluded = "FCH8108";

    /// <summary>FCH8109: a warning: a rate or percentage was averaged with weights, because its numerator and denominator weren't both there (runs only).</summary>
    public const string RateWeighted = "FCH8109";

    /// <summary>FCH8201: an error: an ON line names nothing on its slide (runs only).</summary>
    public const string ElementMissing = "FCH8201";

    /// <summary>FCH8202: a warning: slide text over the limits (headline 12 words, 5 bullets of 12 words) was shortened; the original is in the warning and the manifest (runs only).</summary>
    public const string TextShortened = "FCH8202";

    /// <summary>FCH8203: a warning: a number in the speaker notes isn't in the slide's data (runs only).</summary>
    public const string NumberMismatch = "FCH8203";

    /// <summary>FCH8204: information: speaker notes were written for a slide without NOTES (runs only).</summary>
    public const string NotesGenerated = "FCH8204";

    /// <summary>FCH8205: a warning: the handout PDF wasn't written (runs only).</summary>
    public const string HandoutSkipped = "FCH8205";

    /// <summary>FCH8206: a warning: no template layout has the LAYOUT's name; the closest one was used (runs only).</summary>
    public const string LayoutClosest = "FCH8206";

    /// <summary>FCH8207: a warning: a pivot table was cut to 8 rows and 6 columns on its slide; the full table is on an appendix slide (runs only).</summary>
    public const string PivotCut = "FCH8207";

    /// <summary>FCH8208: a warning: a Redraw picture couldn't be read as a diagram, so it is kept as a picture (runs only).</summary>
    public const string DiagramNotRead = "FCH8208";

    /// <summary>FCH8301: a warning: a doodle video or narration misses its target length even after the ±10 % speaking-rate change (M13.2, M13.3) (runs only).</summary>
    public const string LengthMissed = "FCH8301";

    /// <summary>FCH8302: an error: FFmpeg isn't installed on the server, so Video or Audio can't encode (runs only).</summary>
    public const string FfmpegMissing = "FCH8302";

    /// <summary>FCH8303: an error: FFmpeg has no H.264 or no AAC encoder (runs only).</summary>
    public const string EncoderMissing = "FCH8303";

    /// <summary>FCH8304: a warning (an error for Confidential words): the voice engine can't speak the deck's or document's language, or has no voice of the chosen gender (runs only).</summary>
    public const string VoiceUnsuited = "FCH8304";

    /// <summary>FCH8305: information: the voice engine gave no word timings, so they were estimated from the text (runs only).</summary>
    public const string TimingsEstimated = "FCH8305";

    /// <summary>FCH8306: a warning: a scene had more than 7 elements, so trailing points were grouped (runs only).</summary>
    public const string ElementsGrouped = "FCH8306";

    /// <summary>FCH8307: an error: the video storyboard names a slide the deck doesn't have (runs only).</summary>
    public const string VideoSlideMissing = "FCH8307";

    /// <summary>FCH8308: a warning: a beat points at an element the slide doesn't have; the previous element stays on screen (runs only).</summary>
    public const string BeatTargetMissing = "FCH8308";

    /// <summary>FCH8309: a warning: the music file can't be read, or is too large or too long, so the video or narration has no music (runs only).</summary>
    public const string MusicUnreadable = "FCH8309";

    /// <summary>FCH8310: an error: no installed TrueType font was found to letter the text (runs only).</summary>
    public const string FontMissing = "FCH8310";

    /// <summary>FCH8311: an error: a Confidential deck or document with a voice source that isn't on this server (runs only).</summary>
    public const string HostedVoiceConfidential = "FCH8311";

    /// <summary>FCH8312: information: a pivot table was reduced to the cells the key message names, or to a bar chart of totals (runs only).</summary>
    public const string PivotReduced = "FCH8312";

    /// <summary>FCH8313: information: no doodle fits a SHOW phrase, so the phrase is lettered instead (runs only).</summary>
    public const string DoodleLettered = "FCH8313";

    /// <summary>FCH8314: a warning: an unknown SPECIAL instruction or an unreadable video storyboard value, kept as a note and ignored (runs only).</summary>
    public const string UnknownSpecial = "FCH8314";

    /// <summary>FCH8315: an error: no voice engine is available: no local engine installed and no credential set (runs only).</summary>
    public const string NoVoiceEngine = "FCH8315";

    /// <summary>FCH8316: information: the video storyboard's Length differs from Target minutes; the storyboard wins (runs only).</summary>
    public const string LengthFromStoryboard = "FCH8316";

    /// <summary>FCH8401: an error: Audio has no input (no Deck linked, no Document set) or both (runs only).</summary>
    public const string NarrationInputMissing = "FCH8401";

    /// <summary>FCH8402: an error: the document can't be narrated: no reader for its type, too large, or no text left after clean-up (runs only).</summary>
    public const string NarrationDocumentUnreadable = "FCH8402";

    /// <summary>FCH8403: a warning (an error when nothing is left): Part to narrate names slides, pages or chapters the input doesn't have (runs only).</summary>
    public const string NarrationRangeOutside = "FCH8403";

    /// <summary>FCH8404: an error: FFmpeg has no MP3 encoder (libmp3lame, libshine or mp3_mf) (runs only).</summary>
    public const string Mp3EncoderMissing = "FCH8404";

    /// <summary>FCH8405: information: tables, figures, code or formulas were spoken as a short description instead of read (runs only).</summary>
    public const string NarrationDescribed = "FCH8405";

    /// <summary>FCH8406: information: clean-up left out running headers and footers, page numbers, contents, footnote markers, links or repeated text (runs only).</summary>
    public const string NarrationCleanedUp = "FCH8406";

    /// <summary>FCH8407: a warning: a narration notes Skip name matches no chapter, or the notes use a label Audio doesn't know (runs only).</summary>
    public const string NarrationNoteUnmatched = "FCH8407";

    /// <summary>FCH8408: a warning: the assistant's rewrite or summary of a chapter holds a number the chapter doesn't, so the rules' version is used (runs only).</summary>
    public const string NarrationNumberAdded = "FCH8408";

    /// <summary>FCH8409: information: the document has no headings, so it is one chapter (runs only).</summary>
    public const string NarrationNoHeadings = "FCH8409";

    /// <summary>FCH7001: an ontology can't be read as YAML or JSON (the message gives the line and column).</summary>
    public const string OntologyUnreadable = "FCH7001";

    /// <summary>FCH7002: warning: an ontology key NeuRail doesn't use; it is kept and written back unchanged.</summary>
    public const string OntologyUnsupportedKey = "FCH7002";

    /// <summary>FCH7003: an ontology uses a YAML anchor, alias, merge key or tag, which JSON can't hold.</summary>
    public const string OntologyYamlFeature = "FCH7003";

    /// <summary>FCH7004: warning: an ontology has a comment, which isn't kept when it is saved; use <c>description</c>.</summary>
    public const string OntologyCommentNotKept = "FCH7004";

    /// <summary>FCH7005: an ontology value has the wrong type for its key, such as a list where text belongs.</summary>
    public const string OntologyWrongType = "FCH7005";

    /// <summary>FCH7006: an ontology is over a limit: size, classes, slots, nesting, import depth, or issues listed.</summary>
    public const string OntologyTooLarge = "FCH7006";

    /// <summary>FCH7007: an ontology mapping names the same key twice.</summary>
    public const string OntologyDuplicateKey = "FCH7007";

    /// <summary>FCH7008: an ontology is empty, holds more than one YAML document, or isn't a mapping.</summary>
    public const string OntologyNotAMapping = "FCH7008";

    /// <summary>FCH7009: an ontology <c>pattern</c> isn't a valid regular expression.</summary>
    public const string OntologyInvalidPattern = "FCH7009";

    /// <summary>FCH7101: an ontology range (or <c>default_range</c>, <c>typeof</c>) names no class, type or enum.</summary>
    public const string OntologyUndefinedRange = "FCH7101";

    /// <summary>FCH7102: an ontology class lists a slot that isn't defined under <c>slots</c>.</summary>
    public const string OntologyUndefinedSlot = "FCH7102";

    /// <summary>FCH7103: an ontology <c>is_a</c> names no class.</summary>
    public const string OntologyUndefinedClass = "FCH7103";

    /// <summary>FCH7104: an ontology imports a name that is neither <c>linkml:types</c> nor a workspace ontology.</summary>
    public const string OntologyUndefinedImport = "FCH7104";

    /// <summary>FCH7105: two ontology names clash: a class, type or enum with the same name, or two that differ only in case.</summary>
    public const string OntologyDuplicateName = "FCH7105";

    /// <summary>FCH7106: warning: an ontology link points to a class with no identifier, so it can't be matched.</summary>
    public const string OntologyLinkWithoutIdentifier = "FCH7106";

    /// <summary>FCH7107: warning: an ontology <c>neurail.source</c> names a source NeuRail doesn't know.</summary>
    public const string OntologyUnknownSource = "FCH7107";

    /// <summary>FCH7108: warning: an ontology <c>neurail.table</c> or <c>neurail.column</c> isn't in the source NeuRail found.</summary>
    public const string OntologyUnknownColumn = "FCH7108";

    /// <summary>FCH7109: an ontology value looks like a connection string, credential or secret, which an ontology never holds.</summary>
    public const string OntologySecret = "FCH7109";

    /// <summary>FCH7110: an ontology name is empty, too long or holds control characters.</summary>
    public const string OntologyInvalidName = "FCH7110";

    /// <summary>FCH7111: warning: an ontology <c>slot_usage</c> narrows a slot its class doesn't have.</summary>
    public const string OntologyUsageWithoutSlot = "FCH7111";

    /// <summary>FCH7112: an ontology <c>neurail.status</c> or <c>neurail.sensitivity</c> has a value NeuRail doesn't know.</summary>
    public const string OntologyInvalidAnnotation = "FCH7112";

    /// <summary>FCH7113: warning: an ontology list names the same item twice.</summary>
    public const string OntologyRepeatedItem = "FCH7113";

    /// <summary>FCH7114: an ontology thing made from a column (<c>neurail.values_of</c>) names no source or no table.</summary>
    public const string OntologyValuesOfWithoutTable = "FCH7114";

    /// <summary>FCH7201: an ontology slot's cardinality disagrees with itself or with a class's <c>slot_usage</c>.</summary>
    public const string OntologyCardinalityConflict = "FCH7201";

    /// <summary>FCH7202: ontology classes form an <c>is_a</c> cycle.</summary>
    public const string OntologyInheritanceCycle = "FCH7202";

    /// <summary>FCH7203: ontology imports form a cycle.</summary>
    public const string OntologyImportCycle = "FCH7203";

    /// <summary>FCH7204: an ontology slot's <c>minimum_cardinality</c> is above its <c>maximum_cardinality</c>.</summary>
    public const string OntologyMinAboveMax = "FCH7204";

    /// <summary>FCH7205: an ontology link joins a number to text: its column and the target's identifier have different kinds of type.</summary>
    public const string OntologyTypeMismatch = "FCH7205";

    /// <summary>FCH7206: an ontology class has more than one identifier.</summary>
    public const string OntologyTwoIdentifiers = "FCH7206";

    /// <summary>
    /// FCH7207: an ontology alias is used by two things, or is another thing's name; or, within one thing, by two of its
    /// details and links.
    /// </summary>
    public const string OntologyAliasReused = "FCH7207";

    /// <summary>FCH7208: an ontology identifier holds many values, so it can't identify one thing.</summary>
    public const string OntologyIdentifierMultivalued = "FCH7208";

    /// <summary>
    /// FCH7209: an ontology thing made from a column (<c>neurail.values_of</c>) isn't exactly one detail that reads the
    /// column and is the identifier.
    /// </summary>
    public const string OntologyValuesOfShape = "FCH7209";

    /// <summary>FCH7210: an ontology <c>title</c> is empty, longer than 60 characters or more than one line.</summary>
    public const string OntologyTitleInvalid = "FCH7210";

    /// <summary>FCH7301: real data breaks an ontology rule on a sample, such as a required detail that is empty in some rows (a warning).</summary>
    public const string OntologySampleRuleBroken = "FCH7301";

    /// <summary>FCH7302: fewer than half of a link's values find their target on a sample (a warning).</summary>
    public const string OntologyLinkOverlapLow = "FCH7302";

    /// <summary>FCH7303: a thing's source or table couldn't be read for the sample check (a warning; the check skipped it).</summary>
    public const string OntologySampleUnreadable = "FCH7303";

    /// <summary>FCH7304: a detail's sample values look sensitive (emails, phone or card numbers) but it isn't Confidential (a warning).</summary>
    public const string OntologyValuesLookSensitive = "FCH7304";

    /// <summary>FCH7305: a thing's identifier repeats or is empty in some of the rows read (a warning), so a link may find the wrong row.</summary>
    public const string OntologyIdentifierNotUnique = "FCH7305";

    /// <summary>FCH7306: rows lead back to themselves through a link from a thing to itself (a warning), such as two people who report to each other.</summary>
    public const string OntologySelfLinkLoop = "FCH7306";

    /// <summary>
    /// FCH7601: a detail's sensitivity was lowered by a user (a warning that can't be suppressed while the override stands,
    /// spec §5.5b); shown in Check, on the map, at the start of a run's trace and in the SARIF export.
    /// </summary>
    public const string SensitivityLowered = "FCH7601";

    /// <summary>FCH7602: a lowered sensitivity has no reason: <c>neurail.sensitivity_override</c> needs <c>reason</c> (an error).</summary>
    public const string SensitivityLoweredWithoutReason = "FCH7602";

    /// <summary>
    /// FCH7603: information on a run: a Data Table read with no ontology tagged columns Confidential by their names or
    /// values, so they are masked (DEC-108). The message lists them and why; the Ontology button changes a tag.
    /// </summary>
    public const string ColumnsTaggedByHints = "FCH7603";

    /// <summary>
    /// FCH7604: a reminder on a run: a table or file whose columns a person allowed to show changed since its ontology was last
    /// saved (a warning), or NeuRail couldn't tell its columns apart (an information). What the person set still counts.
    /// </summary>
    public const string SourceChangedSinceReview = "FCH7604";

    /// <summary>
    /// FCH7605: on a run, a joined table (Data Map) may hold less than it seems: a source had more rows than were read, or
    /// several rows share an ID, so none was picked (a warning); or links of the map couldn't be followed (an information).
    /// </summary>
    public const string JoinedDataIncomplete = "FCH7605";

    /// <summary>FCH7401: QueryGuard: the query isn't a read (it writes, changes the schema, a setting or a transaction).</summary>
    public const string QueryNotARead = "FCH7401";

    /// <summary>FCH7402: QueryGuard: the query builds and runs another query (<c>EXEC</c>, <c>sp_executesql</c>).</summary>
    public const string QueryDynamic = "FCH7402";

    /// <summary>FCH7403: QueryGuard: the text holds more than one statement.</summary>
    public const string QueryManyStatements = "FCH7403";

    /// <summary>FCH7404: QueryGuard: a comment holds code, a hint or another comment, which could hide what runs.</summary>
    public const string QueryHiddenComment = "FCH7404";

    /// <summary>FCH7405: QueryGuard: a value is written into a query that must take its values as parameters, such as one a model wrote.</summary>
    public const string QueryLiteralValue = "FCH7405";

    /// <summary>FCH7406: QueryGuard: the query reads the system catalog (<c>sys.*</c>, <c>sqlite_master</c>, <c>@@</c> values); <c>INFORMATION_SCHEMA</c> is allowed.</summary>
    public const string QuerySystemCatalog = "FCH7406";

    /// <summary>FCH7407: QueryGuard: the query reads a table or column that isn't a confirmed thing or detail of the ontology (drafts don't count).</summary>
    public const string QueryOutsideOntology = "FCH7407";

    /// <summary>FCH7408: QueryGuard: the query joins two tables with no confirmed link between their things.</summary>
    public const string QueryUnconfirmedLink = "FCH7408";

    /// <summary>FCH7410: QueryGuard: a fill (<c>{{item}}</c>, <c>$var:</c>) would name a table or column; fills are only ever values.</summary>
    public const string QueryFillAsName = "FCH7410";

    /// <summary>FCH7411: QueryGuard: the query reaches outside the database: files, extensions, other databases or servers, waits or server control.</summary>
    public const string QueryReachesOutside = "FCH7411";

    /// <summary>FCH7412: QueryGuard: the query can't be read in its dialect: a syntax error, or a comment, text or name that isn't closed.</summary>
    public const string QueryUnreadable = "FCH7412";

    /// <summary>FCH7413: QueryGuard: the query is empty, only a comment, or longer than the limit.</summary>
    public const string QueryEmptyOrTooLong = "FCH7413";

    /// <summary>FCH7501: QueryGuard warning: the query has no row limit (<c>LIMIT</c>, <c>TOP</c>, <c>FETCH</c>) where nothing else caps the rows.</summary>
    public const string QueryNoRowLimit = "FCH7501";

    /// <summary>FCH7502: QueryGuard warning: <c>SELECT *</c> reads every column, including ones added later.</summary>
    public const string QuerySelectStar = "FCH7502";

    /// <summary>FCH7503: QueryGuard warning: a join with no filter, which can multiply the rows.</summary>
    public const string QueryJoinWithoutFilter = "FCH7503";

    /// <summary>FCH7504: QueryGuard warning: a cross product (<c>CROSS JOIN</c>, <c>FROM a, b</c> without a <c>WHERE</c>, <c>ON 1 = 1</c>).</summary>
    public const string QueryCrossProduct = "FCH7504";

    /// <summary>FCH7505: QueryGuard warning: a number written as text is compared, such as <c>amount = '100'</c>.</summary>
    public const string QueryNumberAsText = "FCH7505";

    /// <summary>FCH7506: QueryGuard warning: a date filter with only one bound, such as <c>day &gt;= '2026-03-01'</c> without an upper one.</summary>
    public const string QueryOpenDateRange = "FCH7506";
}
