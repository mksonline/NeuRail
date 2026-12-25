namespace NeuRail.Infrastructure.Audit;

/// <summary>The audit event types (<c>docs/SECURITY.md</c>, rate limiting and audit).</summary>
public static class AuditEventTypes
{
    /// <summary>The first-run setup created the admin account.</summary>
    public const string SetupCompleted = "setup.completed";

    /// <summary>A user signed in.</summary>
    public const string SignInSucceeded = "sign-in.succeeded";

    /// <summary>A sign-in failed.</summary>
    public const string SignInFailed = "sign-in.failed";

    /// <summary>Too many failed sign-ins locked an account.</summary>
    public const string LockedOut = "sign-in.locked-out";

    /// <summary>A credential was created.</summary>
    public const string CredentialCreated = "credential.created";

    /// <summary>A credential was changed.</summary>
    public const string CredentialUpdated = "credential.updated";

    /// <summary>A credential was deleted.</summary>
    public const string CredentialDeleted = "credential.deleted";

    /// <summary>A project was deleted.</summary>
    public const string ProjectDeleted = "project.deleted";

    /// <summary>A project's artifact cache was cleared (Settings → Storage, DEC-092).</summary>
    public const string ArtifactsCleared = "artifacts.cleared";

    /// <summary>A user moved one artifact to the trash from the Artifacts view (DEC-093).</summary>
    public const string ArtifactDeleted = "artifacts.deleted";

    /// <summary>A user downloaded a file a widget made (DEC-099), such as a deck or a video.</summary>
    public const string FileDownloaded = "artifacts.downloaded";

    /// <summary>A project was exported as a project file (R4.5, DEC-109); the subject is the project's name.</summary>
    public const string ProjectExported = "project.exported";

    /// <summary>An export was refused because a property value looks like a secret (R4.5, DEC-109); the subject is the project's name.</summary>
    public const string ProjectExportRefused = "project.export-refused";

    /// <summary>A project was imported from a project file (R1.11, R1.32).</summary>
    public const string ProjectImported = "project.imported";

    /// <summary>A variable was deleted.</summary>
    public const string VariableDeleted = "variable.deleted";

    /// <summary>An API key was created; the subject is its name, never its value.</summary>
    public const string ApiKeyCreated = "api-key.created";

    /// <summary>An API key's description or value was replaced; the subject is its name, never its value.</summary>
    public const string ApiKeyUpdated = "api-key.updated";

    /// <summary>An API key was deleted.</summary>
    public const string ApiKeyDeleted = "api-key.deleted";

    /// <summary>A run was refused an API key: a host it isn't bound to, or a usage limit (R1.51). Never the value.</summary>
    public const string ApiKeyRefused = "api-key.refused";

    /// <summary>An assistant was created.</summary>
    public const string AssistantCreated = "assistant.created";

    /// <summary>An assistant was changed.</summary>
    public const string AssistantUpdated = "assistant.updated";

    /// <summary>An assistant was deleted.</summary>
    public const string AssistantDeleted = "assistant.deleted";

    /// <summary>A document store was created; the subject is its name.</summary>
    public const string DocumentStoreCreated = "document-store.created";

    /// <summary>A document store's settings changed; the subject is its name.</summary>
    public const string DocumentStoreUpdated = "document-store.updated";

    /// <summary>A OneDrive or Google Drive store was connected; the subject is its name, never a token.</summary>
    public const string DocumentStoreConnected = "document-store.connected";

    /// <summary>A document store was deleted.</summary>
    public const string DocumentStoreDeleted = "document-store.deleted";

    /// <summary>A file was uploaded to an uploaded-files store; the subject is the store's name and the file's path.</summary>
    public const string DocumentStoreFileAdded = "document-store.file-added";

    /// <summary>A file of an uploaded-files store was deleted; the subject is the store's name and the file's path.</summary>
    public const string DocumentStoreFileDeleted = "document-store.file-deleted";

    /// <summary>Someone downloaded a file of a document store, from a joined row that names it.</summary>
    public const string DocumentStoreFileDownloaded = "document-store.file-downloaded";

    /// <summary>A tool was added (DEC-033); the subject is its name.</summary>
    public const string ToolCreated = "tool.created";

    /// <summary>A tool changed; the subject is its name.</summary>
    public const string ToolUpdated = "tool.updated";

    /// <summary>A tool was deleted; the subject is its name.</summary>
    public const string ToolDeleted = "tool.deleted";

    /// <summary>A project confirmed a tool before its first run (DEC-033); the subject is the tool's name.</summary>
    public const string ToolConfirmed = "tool.confirmed";

    /// <summary>
    /// A tool ran, in a workflow or as a Test run (DEC-033); the subject is its name, the outcome, the exit code and the
    /// time, never its inputs or outputs.
    /// </summary>
    public const string ToolRun = "tool.run";

    /// <summary>Runs were deleted from Executions; the subject is how many, and the run, or the cutoff and project.</summary>
    public const string RunsDeleted = "runs.deleted";

    /// <summary>A project was saved as a template; the subject is the template's title and id.</summary>
    public const string TemplateSaved = "template.saved";

    /// <summary>A template was deleted; the subject is its title and id.</summary>
    public const string TemplateDeleted = "template.deleted";

    /// <summary>A 6-digit account code was sent; the subject is its purpose, never the code (DEC-037).</summary>
    public const string AccountCodeSent = "account.code-sent";

    /// <summary>Someone asked for a password reset code on the sign-in page; the subject is the matched user name.</summary>
    public const string PasswordResetRequested = "account.reset-requested";

    /// <summary>A password was reset with a code.</summary>
    public const string PasswordReset = "account.password-reset";

    /// <summary>A signed-in user changed their password with the current one.</summary>
    public const string PasswordChanged = "account.password-changed";

    /// <summary>A user changed their user name; the subject is the new name.</summary>
    public const string UserNameChanged = "account.username-changed";

    /// <summary>A user confirmed their email with a code.</summary>
    public const string EmailConfirmed = "account.email-confirmed";

    /// <summary>A user moved their account to another email.</summary>
    public const string EmailChanged = "account.email-changed";

    /// <summary>A user saved their profile; the values are personal data and stay out of the audit log (DEC-038).</summary>
    public const string ProfileUpdated = "account.profile-updated";

    /// <summary>A project was created (R4.10); the subject is its id, and the details say how: new, import, duplicate or template.</summary>
    public const string ProjectCreated = "project.created";

    /// <summary>A project's name, description, category or Configuration was changed (R4.10); the subject is its id.</summary>
    public const string ProjectUpdated = "project.updated";

    /// <summary>A workflow was saved (R4.10); the subject is the project's id and the workflow's, and the details hold the new version and the workflow's hash.</summary>
    public const string WorkflowSaved = "workflow.saved";

    /// <summary>
    /// A run started (R4.10), written before its first step so a run that dies leaves a trace; the subject is the
    /// project's id and the workflow's, and the details hold the run's id, the workflow's hash, the trigger and whether
    /// the user was an administrator.
    /// </summary>
    public const string RunStarted = "run.started";

    /// <summary>A run ended (R4.10); the details hold the run's id, how it ended, how long it took, its steps and its tokens.</summary>
    public const string RunFinished = "run.finished";

    /// <summary>
    /// A paused run continued with edits (DEC-091, Iteration 4 close): the subject is the project's id and the workflow's,
    /// and the details hold the run's id, the edited widget's id and the hash of the workflow as it now runs, so the audit
    /// names what ran after the edit and not only what started.
    /// </summary>
    public const string RunEdited = "run.edited";

    /// <summary>
    /// The person who started a run answered a widget that asked before it acted (R7.7, DEC-141): the subject is the
    /// project's id and the workflow's, and the details hold the run's id, the widget's id, the tool's name, the
    /// question's id and the answer; never the inputs' values.
    /// </summary>
    public const string RunApproval = "run.approval";

    /// <summary>A user deleted one remembered chat (R2.7); the subject is its title.</summary>
    public const string ConversationDeleted = "conversation.deleted";

    /// <summary>A user deleted all their remembered chats (R2.7); the subject is how many.</summary>
    public const string ConversationsDeleted = "conversation.deleted-all";

    /// <summary>An ontology was created; the subject is its name.</summary>
    public const string OntologyCreated = "ontology.created";

    /// <summary>An ontology was saved; the subject is its name.</summary>
    public const string OntologyUpdated = "ontology.updated";

    /// <summary>An ontology was imported from a YAML or JSON file; the subject is its name.</summary>
    public const string OntologyImported = "ontology.imported";

    /// <summary>An ontology was deleted; the subject is its name.</summary>
    public const string OntologyDeleted = "ontology.deleted";

    /// <summary>Part of an ontology was reset to its suggested baseline; the subject is the name and the scope.</summary>
    public const string OntologyReset = "ontology.reset";

    /// <summary>An ontology's suggested baseline was refreshed from its sources; the subject is its name.</summary>
    public const string OntologySuggestionsRefreshed = "ontology.suggestions-refreshed";

    /// <summary>
    /// A save lowered a detail's sensitivity; the subject names the ontology, the detail, from, to and the reason given.
    /// </summary>
    public const string OntologySensitivityLowered = "ontology.sensitivity-lowered";

    /// <summary>
    /// A person saved what they say about a table or file, or accepted that it changed; the subject is the source and the
    /// table. A tag they lowered is also <see cref="OntologySensitivityLowered"/>.
    /// </summary>
    public const string SourceEdited = "source.edited";
}
