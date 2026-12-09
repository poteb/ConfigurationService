namespace pote.Config.Admin.Api.Changes;

/// <summary>How the <see cref="AffectedSetCalculator"/> treats encrypted content (spec: Computing the affected set).</summary>
public enum CalculatorMode
{
    /// <summary>For MCP agents: encrypted content is redacted to identity placeholders and never compared or returned.</summary>
    Agent,

    /// <summary>For the admin UI (Revert): no redaction; humans can read encrypted content in the UI today.</summary>
    Human
}
