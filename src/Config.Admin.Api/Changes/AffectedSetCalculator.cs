using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using pote.Config.Admin.Api.Mcp;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Changes;

/// <summary>
/// Computes which pairs and environments a proposed header change affects (spec: Computing the affected set, steps
/// 1–10; New-problem rule; Encrypted headers). Pure: it works on a loaded <see cref="ConfigurationSnapshot"/>, touches no
/// database and no MCP types, and resolves with the real parser over a <see cref="SnapshotDataProvider"/> per state.
/// <list type="number">
/// <item>Candidates: the changed header plus every live header that references its old or new name, directly or
/// transitively (reference scan of the before and the after state, united), plus every header with a computed reference
/// name (<see cref="ReferenceScan.UnresolvedReferenceHeaderIds"/>) and the headers that reference it.</item>
/// <item>Pairs per candidate, keyed by (header id, header name in that state, application id, environment id): every pair
/// with an active section before or after. A rename turns every old-name pair into "only before" and every new-name
/// pair into "only after".</item>
/// <item>Overlaps (≥ 2 active sections of one header for a pair) are a problem and make the pair affected.</item>
/// <item>More than <see cref="MaxResolutions"/> resolutions (pairs × 2) → <see cref="ChangeTooLargeException"/>.</item>
/// <item>Each pair is resolved in both states as <c>{"Base":"$ref:&lt;name&gt;#"}</c>, without
/// <c>generated_timestamp_utc</c>. Agent mode: encrypted content becomes a placeholder with a per-run nonce
/// (<c>&lt;encrypted:{nonce}: Header#path&gt;</c>), so no literal can compare equal to it; the result shows the display
/// form <c>&lt;encrypted: Header#path&gt;</c>. An encrypted candidate is not resolved (all its pairs affected); a pair whose
/// output holds a placeholder of an encrypted candidate is affected; a tie in the selection rule is affected and a
/// problem.</item>
/// <item>Different output (<see cref="JToken.DeepEquals(JToken, JToken)"/>) → affected, with a <see cref="JsonPathDiff"/>.</item>
/// <item>Affected environments by id (names for display).</item>
/// <item>New problems = after − before (multiset); the changed header's own removed pairs are exempt from its root
/// "Reference could not be resolved".</item>
/// <item><see cref="AffectedSetResult.StoredOnly"/>: nothing affected but the proposal differs from the current header.</item>
/// <item>Fingerprint: SHA-256 over the canonical evaluation (display form) and the snapshot stamp.</item>
/// </list>
/// </summary>
public sealed class AffectedSetCalculator
{
    public const int MaxResolutions = 5000;
    public const string TimestampProperty = "generated_timestamp_utc";
    public const string DisplayPrefix = "<encrypted: ";

    /// <summary>
    /// Evaluates the change from <paramref name="currentHeader"/> (a live header of the snapshot, <c>null</c> for a
    /// create) to <paramref name="proposedHeader"/> (same id; deleted sections are ignored). The before state is the
    /// snapshot; the after state is the snapshot with the proposed header in place of the current one.
    /// </summary>
    /// <exception cref="ChangeTooLargeException">More than <see cref="MaxResolutions"/> resolutions.</exception>
    public async Task<AffectedSetResult> Calculate(ConfigurationSnapshot snapshot, ConfigurationHeader? currentHeader,
        ConfigurationHeader proposedHeader, CalculatorMode mode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(proposedHeader);

        ConfigurationHeader? current = null;
        if (currentHeader != null)
        {
            if (!string.Equals(currentHeader.Id, proposedHeader.Id, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The proposed header must have the id of the current header.", nameof(proposedHeader));
            current = snapshot.FindHeader(currentHeader.Id)
                      ?? throw new ArgumentException("The current header is not a live header of the snapshot.", nameof(currentHeader));
        }
        else if (snapshot.FindHeader(proposedHeader.Id) != null)
        {
            throw new ArgumentException("A create needs an id that no live header has.", nameof(proposedHeader));
        }

        var proposed = ConfigurationSnapshot.LiveCopy(proposedHeader);
        if (current != null)
            proposed.Id = current.Id;

        return await new Run(snapshot, current, proposed, mode).Execute(cancellationToken);
    }

    /// <summary>One evaluation: its nonce, both states and the per-resolution tie collector.</summary>
    private sealed class Run
    {
        private readonly ConfigurationSnapshot _snapshot;
        private readonly ConfigurationHeader? _current;
        private readonly ConfigurationHeader _proposed;
        private readonly CalculatorMode _mode;
        private readonly string _noncePrefix;
        private readonly Regex _noncePlaceholder;
        private readonly Func<string, string, string>? _redact;
        private readonly Dictionary<string, Application> _applications;
        private readonly Dictionary<string, DbModel.Environment> _environments;
        private HashSet<string>? _ties;

        public Run(ConfigurationSnapshot snapshot, ConfigurationHeader? current, ConfigurationHeader proposed, CalculatorMode mode)
        {
            _snapshot = snapshot;
            _current = current;
            _proposed = proposed;
            _mode = mode;
            _noncePrefix = $"<encrypted:{Guid.NewGuid():N}: ";
            _noncePlaceholder = new Regex(Regex.Escape(_noncePrefix) + "(?<name>[^#]*)#");
            _redact = mode == CalculatorMode.Agent ? (name, field) => $"{_noncePrefix}{name}#{field}>" : null;
            _applications = new Dictionary<string, Application>(StringComparer.OrdinalIgnoreCase);
            foreach (var application in snapshot.Applications)
                _applications.TryAdd(application.Id, application);
            _environments = new Dictionary<string, DbModel.Environment>(StringComparer.OrdinalIgnoreCase);
            foreach (var environment in snapshot.Environments)
                _environments.TryAdd(environment.Id, environment);
        }

        public async Task<AffectedSetResult> Execute(CancellationToken cancellationToken)
        {
            var beforeProvider = new SnapshotDataProvider(_snapshot, null, _mode, OnTie);
            var afterProvider = new SnapshotDataProvider(_snapshot, _proposed, _mode, OnTie);

            // 1. Candidates.
            var candidates = Candidates(beforeProvider.Headers, afterProvider.Headers);
            var encryptedNames = candidates.Where(c => c.Encrypted)
                .SelectMany(c => new[] { c.Before?.Name, c.After?.Name })
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // 2–3. Pairs and overlaps.
            var pairs = candidates.SelectMany(Pairs)
                .OrderBy(p => p.Candidate.Id, StringComparer.Ordinal)
                .ThenBy(p => p.ApplicationId, StringComparer.Ordinal)
                .ThenBy(p => p.EnvironmentId, StringComparer.Ordinal)
                .ThenBy(p => p.Name, StringComparer.Ordinal)
                .ToList();

            // 4. Resolution limit.
            var resolutions = pairs.Count * 2;
            if (resolutions > MaxResolutions)
                throw new ChangeTooLargeException(resolutions);

            // 5–8. Resolve, compare, problems.
            var beforeParser = new Parser.Parser(beforeProvider);
            var afterParser = new Parser.Parser(afterProvider);
            var results = new List<AffectedPair>(pairs.Count);
            foreach (var pair in pairs)
                results.Add(await Evaluate(pair, beforeParser, afterParser, encryptedNames, cancellationToken));

            // 7. Affected environments.
            var affectedEnvironments = results.Where(p => p.Affected)
                .Select(p => p.EnvironmentId)
                .Distinct(StringComparer.Ordinal)
                .Select(id => _environments[id])
                .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .Select(e => new AffectedEnvironment(e.Id, e.Name, e.AgentsMayWrite))
                .ToList();

            // 9. Stored only.
            var storedOnly = !results.Any(p => p.Affected) && Differs(_current, _proposed);

            var candidateResults = candidates
                .Select(c => new AffectedCandidate(c.Id, c.Before?.Name, c.After?.Name ?? c.Before!.Name, c.IsChanged, c.Encrypted, c.ReferencesChangedDirectly))
                .ToList();

            // 10. Fingerprint.
            var fingerprint = Fingerprint(candidateResults, results, storedOnly);

            return new AffectedSetResult(_mode, _proposed.Id, candidateResults, results, affectedEnvironments, storedOnly, fingerprint, _snapshot.Stamp);
        }

        private void OnTie(string name) => _ties?.Add(name);

        private List<Candidate> Candidates(IReadOnlyList<ConfigurationHeader> before, IReadOnlyList<ConfigurationHeader> after)
        {
            var names = new[] { _current?.Name, _proposed.Name }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var scanBefore = ReferenceScanner.Scan(before);
            var scanAfter = ReferenceScanner.Scan(after);
            var direct = _current == null ? new HashSet<string>() : scanBefore.ReferencedBy(_current.Name);

            var ids = new HashSet<string>(StringComparer.Ordinal) { _proposed.Id };
            foreach (var name in names)
            {
                ids.UnionWith(scanBefore.TransitiveReferencedBy(name));
                ids.UnionWith(scanAfter.TransitiveReferencedBy(name));
            }

            // Conservative: a header with a computed reference name can reference any header, so it (and every header
            // that references it) is a candidate in every preview.
            foreach (var scan in new[] { scanBefore, scanAfter })
                foreach (var id in scan.UnresolvedReferenceHeaderIds)
                {
                    ids.Add(id);
                    ids.UnionWith(scan.TransitiveReferencedByHeader(id));
                }

            return ids
                .OrderBy(id => id, StringComparer.Ordinal)
                .Select(id =>
                {
                    var beforeHeader = before.FirstOrDefault(h => h.Id == id);
                    var afterHeader = after.FirstOrDefault(h => h.Id == id);
                    var encrypted = _mode == CalculatorMode.Agent
                                    && ((beforeHeader != null && AgentReadService.IsEncrypted(beforeHeader))
                                        || (afterHeader != null && AgentReadService.IsEncrypted(afterHeader)));
                    return new Candidate(id, beforeHeader, afterHeader, id == _proposed.Id, encrypted, direct.Contains(id));
                })
                .ToList();
        }

        private IEnumerable<PairState> Pairs(Candidate candidate)
        {
            var pairs = new List<PairState>();
            if (candidate.Before != null)
                foreach (var ((app, env), count) in Coverage(candidate.Before))
                    pairs.Add(new PairState(candidate, app, env) { NameBefore = candidate.Before.Name, OverlapBefore = count > 1 });

            if (candidate.After != null)
                foreach (var ((app, env), count) in Coverage(candidate.After))
                {
                    var existing = pairs.FirstOrDefault(p => p.ApplicationId == app && p.EnvironmentId == env
                                                             && string.Equals(p.NameBefore, candidate.After.Name, StringComparison.OrdinalIgnoreCase));
                    if (existing == null)
                        pairs.Add(existing = new PairState(candidate, app, env));
                    existing.NameAfter = candidate.After.Name;
                    existing.OverlapAfter = count > 1;
                }

            return pairs;
        }

        /// <summary>(application id, environment id) → number of active sections covering it; ids as the snapshot spells them, unknown ids dropped.</summary>
        private Dictionary<(string App, string Env), int> Coverage(ConfigurationHeader header)
        {
            var coverage = new Dictionary<(string, string), int>();
            foreach (var section in header.Configurations.Where(s => !s.Deleted && s.IsActive))
            {
                var apps = section.Applications.Select(a => _applications.TryGetValue(a, out var app) ? app.Id : null).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
                var envs = section.Environments.Select(e => _environments.TryGetValue(e, out var env) ? env.Id : null).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
                foreach (var app in apps)
                    foreach (var env in envs)
                        coverage[(app, env)] = coverage.TryGetValue((app, env), out var count) ? count + 1 : 1;
            }

            return coverage;
        }

        private async Task<AffectedPair> Evaluate(PairState pair, Parser.Parser beforeParser, Parser.Parser afterParser,
            IReadOnlySet<string> encryptedNames, CancellationToken cancellationToken)
        {
            var application = _applications[pair.ApplicationId];
            var environment = _environments[pair.EnvironmentId];

            if (pair.Candidate.Encrypted)
            {
                // Agent mode: an encrypted candidate is not resolved; no decrypted content is compared or returned.
                return new AffectedPair
                {
                    HeaderId = pair.Candidate.Id, HeaderName = pair.Name,
                    ApplicationId = application.Id, ApplicationName = application.Name,
                    EnvironmentId = environment.Id, EnvironmentName = environment.Name,
                    InBefore = pair.InBefore, InAfter = pair.InAfter, Encrypted = true, Affected = true,
                    BeforeProblems = Array.Empty<string>(), AfterProblems = Array.Empty<string>(),
                    NewProblems = Array.Empty<string>(), Diff = Array.Empty<JsonPathDiffEntry>()
                };
            }

            var overlap = $"overlapping sections for {application.Name} × {environment.Name}";
            var before = await Resolve(beforeParser, pair.NameBefore ?? pair.NameAfter!, pair, pair.OverlapBefore ? overlap : null, cancellationToken);
            var after = await Resolve(afterParser, pair.NameAfter ?? pair.NameBefore!, pair, pair.OverlapAfter ? overlap : null, cancellationToken);

            var affected = !pair.InBefore || !pair.InAfter
                           || pair.OverlapBefore || pair.OverlapAfter || before.Tie || after.Tie
                           || !JToken.DeepEquals(before.Output, after.Output)
                           || HoldsPlaceholderOf(before.Output, encryptedNames) || HoldsPlaceholderOf(after.Output, encryptedNames);

            IReadOnlyList<JsonPathDiffEntry> diff;
            if (!pair.InAfter)
                diff = new[] { new JsonPathDiffEntry(JsonPathDiff.Root, JsonPathDiff.Removed, Display(before.Output), null) };
            else if (!pair.InBefore)
                diff = new[] { new JsonPathDiffEntry(JsonPathDiff.Root, JsonPathDiff.Added, null, Display(after.Output)) };
            else
                diff = JsonPathDiff.Compute(before.Output, after.Output, t => Display(t)!);

            var newProblems = MultisetMinus(after.Problems, before.Problems);
            if (pair.Candidate.IsChanged && pair.InBefore && !pair.InAfter)
                newProblems.Remove($"Reference could not be resolved, $ref:{pair.NameBefore}#");

            return new AffectedPair
            {
                HeaderId = pair.Candidate.Id, HeaderName = pair.Name,
                ApplicationId = application.Id, ApplicationName = application.Name,
                EnvironmentId = environment.Id, EnvironmentName = environment.Name,
                InBefore = pair.InBefore, InAfter = pair.InAfter, Encrypted = false, Affected = affected,
                Before = pair.InBefore ? (JObject?)Display(before.Output) : null,
                After = pair.InAfter ? (JObject?)Display(after.Output) : null,
                BeforeProblems = before.Problems.Select(DisplayText).ToList(),
                AfterProblems = after.Problems.Select(DisplayText).ToList(),
                NewProblems = newProblems.Select(DisplayText).ToList(),
                Diff = diff
            };
        }

        private async Task<Resolution> Resolve(Parser.Parser parser, string name, PairState pair, string? overlapProblem, CancellationToken cancellationToken)
        {
            var problems = new List<string>();
            if (overlapProblem != null)
                problems.Add(overlapProblem);

            var input = new JObject(new JProperty("Base", $"$ref:{name}#")).ToString(Formatting.None);
            var ties = _ties = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            JObject? output = null;
            try
            {
                // No encryption key: snapshot content is already decrypted and must never be decrypted again.
                var json = await parser.Parse(input, pair.ApplicationId, pair.EnvironmentId, problems.Add, cancellationToken, string.Empty, pair.Candidate.Id, _redact);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    output = JObject.Parse(json);
                    output.Remove(TimestampProperty);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (JsonException ex)
            {
                // The message of a JSON exception can quote the content it failed on: a fixed text instead.
                problems.Add($"resolution failed: {ex.GetType().Name}: a referenced section is not a JSON object or a path is not valid");
            }
            catch (Exception ex)
            {
                // Any exception message can quote configuration content: a fixed text with the type name only.
                problems.Add($"resolution failed: {ex.GetType().Name}: the configuration could not be resolved");
            }
            finally
            {
                _ties = null;
            }

            foreach (var tie in ties.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
                problems.Add($"ambiguous configuration name {tie}");

            return new Resolution(output, problems, ties.Count > 0);
        }

        /// <summary>Agent mode: the output holds a nonce placeholder of an encrypted candidate header.</summary>
        private bool HoldsPlaceholderOf(JObject? output, IReadOnlySet<string> encryptedNames)
        {
            if (output == null || encryptedNames.Count == 0)
                return false;
            return output.Descendants().OfType<JValue>()
                .Where(v => v.Type == JTokenType.String)
                .SelectMany(v => _noncePlaceholder.Matches((string)v.Value!))
                .Any(m => encryptedNames.Contains(m.Groups["name"].Value));
        }

        /// <summary>A copy in the display form: every nonce placeholder becomes <c>&lt;encrypted: Header#path&gt;</c>.</summary>
        private JToken? Display(JToken? token)
        {
            if (token == null)
                return null;
            var copy = token.DeepClone();
            if (_mode != CalculatorMode.Agent)
                return copy;
            if (copy is JValue { Type: JTokenType.String } single)
                return new JValue(DisplayText((string)single.Value!));
            if (copy is JContainer container)
                foreach (var value in container.Descendants().OfType<JValue>().Where(v => v.Type == JTokenType.String).ToList())
                    value.Value = DisplayText((string)value.Value!);
            return copy;
        }

        private string DisplayText(string text) =>
            _mode == CalculatorMode.Agent ? text.Replace(_noncePrefix, DisplayPrefix, StringComparison.Ordinal) : text;

        private string Fingerprint(IReadOnlyList<AffectedCandidate> candidates, IReadOnlyList<AffectedPair> pairs, bool storedOnly)
        {
            var sb = new StringBuilder();
            sb.Append("mode\t").Append(_mode).Append('\n');
            sb.Append("changed\t").Append(J(_proposed.Id)).Append('\n');
            foreach (var c in candidates)
                sb.Append("C\t").Append(J(c.HeaderId)).Append('\t').Append(J(c.NameBefore)).Append('\t').Append(J(c.NameAfter))
                    .Append('\t').Append(Bit(c.Encrypted)).Append(Bit(c.ReferencesChangedDirectly)).Append('\n');
            foreach (var p in pairs)
            {
                sb.Append("P\t").Append(J(p.HeaderId)).Append('\t').Append(J(p.HeaderName)).Append('\t').Append(J(p.ApplicationId))
                    .Append('\t').Append(J(p.EnvironmentId)).Append('\t').Append(Bit(p.InBefore)).Append(Bit(p.InAfter))
                    .Append(Bit(p.Encrypted)).Append(Bit(p.Affected)).Append('\n');
                sb.Append("B\t").Append(Canonical(p.Before)).Append('\n');
                sb.Append("A\t").Append(Canonical(p.After)).Append('\n');
                foreach (var problem in p.BeforeProblems.OrderBy(x => x, StringComparer.Ordinal))
                    sb.Append("pb\t").Append(J(problem)).Append('\n');
                foreach (var problem in p.AfterProblems.OrderBy(x => x, StringComparer.Ordinal))
                    sb.Append("pa\t").Append(J(problem)).Append('\n');
                foreach (var problem in p.NewProblems.OrderBy(x => x, StringComparer.Ordinal))
                    sb.Append("pn\t").Append(J(problem)).Append('\n');
            }

            sb.Append("stored\t").Append(Bit(storedOnly)).Append('\n');
            sb.Append("stamp\n").Append(_snapshot.Stamp.ToCanonicalString());
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));

            static string J(string? value) => JsonConvert.ToString(value);
            static char Bit(bool value) => value ? '1' : '0';
        }

        private static string Canonical(JToken? token) => token == null ? "null" : Sorted(token).ToString(Formatting.None);

        private static JToken Sorted(JToken token) => token switch
        {
            JObject o => new JObject(o.Properties().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => new JProperty(p.Name, Sorted(p.Value)))),
            JArray a => new JArray(a.Select(Sorted)),
            _ => token.DeepClone()
        };

        private static List<string> MultisetMinus(IEnumerable<string> after, IEnumerable<string> before)
        {
            var remaining = after.ToList();
            foreach (var problem in before)
                remaining.Remove(problem);
            return remaining;
        }

        /// <summary>The proposal changes stored data: name, flags, or the live sections (content, flags, scope).</summary>
        private static bool Differs(ConfigurationHeader? current, ConfigurationHeader proposed)
        {
            if (current == null)
                return true;
            if (!string.Equals(current.Name, proposed.Name, StringComparison.Ordinal)
                || current.IsActive != proposed.IsActive
                || current.IsJsonEncrypted != proposed.IsJsonEncrypted
                || current.Configurations.Count != proposed.Configurations.Count)
                return true;

            foreach (var section in current.Configurations)
            {
                var other = proposed.Configurations.FirstOrDefault(s => string.Equals(s.Id, section.Id, StringComparison.OrdinalIgnoreCase));
                if (other == null
                    || !string.Equals(section.Json, other.Json, StringComparison.Ordinal)
                    || section.IsActive != other.IsActive
                    || section.IsJsonEncrypted != other.IsJsonEncrypted
                    || !SameSet(section.Applications, other.Applications)
                    || !SameSet(section.Environments, other.Environments))
                    return true;
            }

            return false;
        }

        private static bool SameSet(IEnumerable<string> a, IEnumerable<string> b) =>
            a.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(b);
    }

    private sealed record Candidate(string Id, ConfigurationHeader? Before, ConfigurationHeader? After, bool IsChanged, bool Encrypted, bool ReferencesChangedDirectly);

    private sealed class PairState
    {
        public PairState(Candidate candidate, string applicationId, string environmentId)
        {
            Candidate = candidate;
            ApplicationId = applicationId;
            EnvironmentId = environmentId;
        }

        public Candidate Candidate { get; }
        public string ApplicationId { get; }
        public string EnvironmentId { get; }
        public string? NameBefore { get; set; }
        public string? NameAfter { get; set; }
        public bool OverlapBefore { get; set; }
        public bool OverlapAfter { get; set; }
        public bool InBefore => NameBefore != null;
        public bool InAfter => NameAfter != null;

        /// <summary>The pair's header name: the name after the change, or the old name for a pair that exists only before.</summary>
        public string Name => NameAfter ?? NameBefore!;
    }

    private sealed record Resolution(JObject? Output, List<string> Problems, bool Tie);
}

/// <summary>The change needs more than <see cref="AffectedSetCalculator.MaxResolutions"/> resolutions.</summary>
public sealed class ChangeTooLargeException : Exception
{
    public ChangeTooLargeException(int resolutions) : base("change affects too many configurations for an agent preview; use the admin UI")
    {
        Resolutions = resolutions;
    }

    public int Resolutions { get; }
}
