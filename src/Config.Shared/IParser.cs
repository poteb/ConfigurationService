namespace pote.Config.Shared
{
    public interface IParser
    {
        Action<string, string> TrackingAction { get; set; }

        /// <summary>Resolves the <c>$ref</c> references in <paramref name="json"/> for the application and environment.</summary>
        /// <param name="redactPlaceholder">
        /// Agent-mode redaction. <c>null</c> (default): no redaction. Otherwise a <c>$ref</c> that hits an encrypted
        /// section resolves to <c>redactPlaceholder(headerName, field)</c>: the content is not decrypted, not parsed and
        /// not followed, and a root <c>Base</c>/<c>base</c> that resolves to such a placeholder stays in place.
        /// </param>
        Task<string> Parse(string json, string application, string environment, Action<string> problems,
            CancellationToken cancellationToken, string encryptionKey, string rootId = "",
            Func<string, string, string> redactPlaceholder = null);
    }
}
