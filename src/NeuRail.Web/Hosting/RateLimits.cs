namespace NeuRail.Web.Hosting;

/// <summary>The rate-limit policy names (<c>docs/SECURITY.md</c>, rate limiting and audit).</summary>
public static class RateLimits
{
    /// <summary>Sign-in attempts.</summary>
    public const string SignIn = "sign-in";

    /// <summary>First-run setup.</summary>
    public const string Setup = "setup";

    /// <summary>Credential Test button.</summary>
    public const string CredentialTest = "credential-test";

    /// <summary>The account API's password and code checks and code sends (R1.43, R1.44).</summary>
    public const string Account = "account";

    /// <summary>Project imports (Iteration 1 · M5).</summary>
    public const string Import = "import";

    /// <summary>Workflow runs (Iteration 1 · M5), Check (M8) and the ontology check (M12.1), which share one budget.</summary>
    public const string Runs = "runs";

    /// <summary>Document store Test, OneDrive connections and their callback (R1.40).</summary>
    public const string DocumentStore = "document-store";

    /// <summary>Every policy.</summary>
    public static IReadOnlyList<string> All { get; } = [SignIn, Setup, CredentialTest, Account, Import, Runs, DocumentStore];
}
