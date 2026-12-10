using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using pote.Config.Admin.Api.Mcp;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Changes;

/// <summary>One section of a <see cref="ChangeInput"/>; applications and environments by name (case-insensitive) or id.</summary>
public sealed record SectionInput(string? Id, bool IsActive, IReadOnlyList<string> Applications, IReadOnlyList<string> Environments, string Json);

/// <summary>
/// The input of <c>preview_change</c> (spec: Write tools, Update semantics of preview_change). No <see cref="Name"/>
/// and no <see cref="Id"/> = a create. <see cref="Sections"/> is the complete new section list.
/// </summary>
public sealed record ChangeInput(string? Name, string? Id, string? NewName, int? ExpectedVersion, IReadOnlyList<SectionInput> Sections)
{
    public bool IsCreate => string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Id);
}

/// <summary>
/// The ids a rebuild at apply reuses from the preview's proposal: the header id (the target, or the new header of a
/// create), the ids given to the input sections without an id (in list order) and the header's creation time.
/// </summary>
public sealed record ProposalIds(string HeaderId, IReadOnlyList<string> NewSectionIds, DateTime CreatedUtc)
{
    /// <summary>Reads the ids from a proposal that <see cref="ProposalBuilder"/> built for <paramref name="input"/>.</summary>
    public static ProposalIds From(ChangeInput input, ConfigurationHeader proposed)
    {
        var newIds = new List<string>();
        for (var i = 0; i < input.Sections.Count && i < proposed.Configurations.Count; i++)
            if (string.IsNullOrWhiteSpace(input.Sections[i].Id))
                newIds.Add(proposed.Configurations[i].Id);
        return new ProposalIds(proposed.Id, newIds, proposed.CreatedUtc);
    }
}

/// <summary>
/// Validates a <see cref="ChangeInput"/> against a <see cref="ConfigurationSnapshot"/> and builds the proposed header
/// (spec: Update semantics of preview_change, Encrypted headers → Writes). Every failed rule is a
/// <see cref="ChangeRefusal"/>; all of them are reported at once. Pure: it changes nothing in the snapshot.
/// <list type="bullet">
/// <item>Create: <c>newName</c>, no <c>expectedVersion</c>, no section ids. Update: <c>expectedVersion</c>; the target by
/// name or id (with <see cref="ProposalIds"/>: by the preview's header id).</item>
/// <item>At least one section; each <c>json</c> is a JSON object; at least one application and one environment, each
/// known (id or case-insensitive name).</item>
/// <item>Section ids unique and non-deleted sections of the target.</item>
/// <item>Names trimmed and non-empty; a create or a rename needs a name of at most <see cref="MaxNameLength"/> characters
/// without <c>#</c>, <c>"</c> or control characters that no other live header has (case-insensitive).</item>
/// <item>An application or environment given by a name that several share is refused with their ids.</item>
/// <item>Agent mode: an encrypted target (header flag or a non-deleted section flag) or <c>EncryptAllJson</c> is refused.</item>
/// </list>
/// The proposal keeps the header's active and encryption flags (create: active, unencrypted), lists the sections in
/// input order (an existing section keeps its encryption flag; a new one gets a new id and no flag), then every other
/// non-deleted section of the target with <c>Deleted = true</c>. Soft-deleted sections are not part of it, so a save
/// leaves them alone. Times: the header's <c>CreatedUtc</c> (create: now); the save sets <c>UpdateUtc</c>.
/// </summary>
public sealed class ProposalBuilder
{
    /// <summary>The length of <c>ConfigurationHeaders.Name</c> (NVARCHAR(200)).</summary>
    public const int MaxNameLength = 200;

    /// <param name="ids">The preview's ids for a rebuild at apply; <c>null</c> for a preview (new ids).</param>
    /// <param name="nowUtc">The creation time of a created header in a preview.</param>
    public RebuildResult Build(ChangeInput input, ConfigurationSnapshot snapshot, CalculatorMode mode, ProposalIds? ids, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(snapshot);

        var refusals = new List<ChangeRefusal>();
        var current = FindTarget(input, snapshot, ids, refusals);

        // Version and name.
        if (input.IsCreate && input.ExpectedVersion != null)
            refusals.Add(ChangeRefusal.Invalid("a create takes no expectedVersion"));
        if (!input.IsCreate && input.ExpectedVersion == null)
            refusals.Add(ChangeRefusal.Invalid("expectedVersion is required for an update; read it with get_configuration"));

        var newName = input.NewName?.Trim();
        if (input.IsCreate && string.IsNullOrEmpty(newName))
            refusals.Add(ChangeRefusal.Invalid("a create needs newName"));
        else if (!input.IsCreate && input.NewName != null && string.IsNullOrEmpty(newName))
            refusals.Add(ChangeRefusal.Invalid("newName must not be empty"));
        else if (!string.IsNullOrEmpty(newName) && (input.IsCreate || current == null || !string.Equals(current.Name, newName, StringComparison.Ordinal))
                 && NameProblem(newName) is { } nameProblem)
            refusals.Add(ChangeRefusal.Invalid(nameProblem));
        else if (!string.IsNullOrEmpty(newName) && (input.IsCreate || (current != null && !HeaderLookup.NameEquals(current.Name, newName))))
        {
            var exceptId = current?.Id ?? ids?.HeaderId;
            if (snapshot.Headers.Any(h => HeaderLookup.NameEquals(h.Name, newName) && !string.Equals(h.Id, exceptId, StringComparison.OrdinalIgnoreCase)))
                refusals.Add(ChangeRefusal.NameTaken(newName));
        }

        // Encryption (agent mode).
        if (mode == CalculatorMode.Agent)
        {
            if (current != null && AgentReadService.IsEncrypted(current))
                refusals.Add(ChangeRefusal.Encrypted(current.Name));
            if (snapshot.EncryptAllJson)
                refusals.Add(ChangeRefusal.EncryptAllJson());
        }

        // Sections.
        var sections = input.Sections ?? Array.Empty<SectionInput>();
        if (sections.Count == 0)
            refusals.Add(ChangeRefusal.Invalid("give at least one section"));

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var resolved = new List<(Configuration? Existing, List<string> Apps, List<string> Envs)>();
        for (var i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            var label = $"section {i + 1}";
            CheckJson(section.Json, label, refusals);

            var apps = Resolve(section.Applications, label, "application", snapshot.Applications.Select(a => (a.Id, a.Name)), refusals);
            var envs = Resolve(section.Environments, label, "environment", snapshot.Environments.Select(e => (e.Id, e.Name)), refusals);

            Configuration? existing = null;
            if (!string.IsNullOrWhiteSpace(section.Id))
            {
                if (!seenIds.Add(section.Id))
                    refusals.Add(ChangeRefusal.Invalid($"section id '{section.Id}' is listed twice"));
                if (input.IsCreate)
                    refusals.Add(ChangeRefusal.Invalid($"{label}: a create takes no section ids"));
                else if (current != null)
                {
                    existing = current.Configurations.FirstOrDefault(c => !c.Deleted && string.Equals(c.Id, section.Id, StringComparison.OrdinalIgnoreCase));
                    if (existing == null)
                        refusals.Add(ChangeRefusal.Invalid($"section '{section.Id}' is not a section of this configuration; omit the id for a new section"));
                }
            }

            resolved.Add((existing, apps, envs));
        }

        if (refusals.Count > 0)
            return RebuildResult.Refused(refusals);
        if (!input.IsCreate && current == null)
            throw new InvalidOperationException("An update without a target must have been refused.");

        // Build.
        var header = new ConfigurationHeader
        {
            Id = current?.Id ?? ids?.HeaderId ?? Guid.NewGuid().ToString(),
            Name = string.IsNullOrEmpty(newName) ? current!.Name : newName,
            CreatedUtc = current?.CreatedUtc ?? ids?.CreatedUtc ?? nowUtc,
            UpdateUtc = current?.UpdateUtc ?? ids?.CreatedUtc ?? nowUtc,
            Deleted = false,
            IsActive = current?.IsActive ?? true,
            IsJsonEncrypted = current?.IsJsonEncrypted ?? false,
            Version = current?.Version ?? 0,
            UpdatedBy = current?.UpdatedBy,
            UpdatedByToken = current?.UpdatedByToken,
            ChangeNote = current?.ChangeNote
        };

        var newIds = new Queue<string>(ids?.NewSectionIds ?? Array.Empty<string>());
        for (var i = 0; i < sections.Count; i++)
        {
            var (existing, apps, envs) = resolved[i];
            header.Configurations.Add(new Configuration
            {
                Id = existing?.Id ?? (newIds.Count > 0 ? newIds.Dequeue() : Guid.NewGuid().ToString()),
                HeaderId = header.Id,
                Json = sections[i].Json,
                CreatedUtc = header.CreatedUtc,
                IsActive = sections[i].IsActive,
                Applications = apps,
                Environments = envs,
                Deleted = false,
                IsJsonEncrypted = existing?.IsJsonEncrypted ?? false
            });
        }

        if (current != null)
        {
            var listed = header.Configurations.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var section in current.Configurations.Where(c => !c.Deleted && !listed.Contains(c.Id)))
                header.Configurations.Add(new Configuration
                {
                    Id = section.Id,
                    HeaderId = header.Id,
                    Json = section.Json,
                    CreatedUtc = header.CreatedUtc,
                    IsActive = section.IsActive,
                    Applications = section.Applications.ToList(),
                    Environments = section.Environments.ToList(),
                    Deleted = true,
                    IsJsonEncrypted = section.IsJsonEncrypted
                });
        }

        return RebuildResult.Success(current, header);
    }

    /// <summary>The target of an update (a live header of the snapshot); <c>null</c> for a create or when not found (then refused).</summary>
    private static ConfigurationHeader? FindTarget(ChangeInput input, ConfigurationSnapshot snapshot, ProposalIds? ids, List<ChangeRefusal> refusals)
    {
        if (input.IsCreate)
        {
            if (ids != null && snapshot.FindHeader(ids.HeaderId) != null)
                refusals.Add(ChangeRefusal.Stale());
            return null;
        }

        if (ids != null)
        {
            var byPreviewId = snapshot.FindHeader(ids.HeaderId);
            if (byPreviewId == null)
                refusals.Add(ChangeRefusal.Invalid(ChangeRefusal.ConfigurationNotFoundMessage));
            return byPreviewId;
        }

        if (!string.IsNullOrWhiteSpace(input.Id))
        {
            var byId = snapshot.FindHeader(input.Id);
            if (byId == null)
            {
                refusals.Add(ChangeRefusal.Invalid(ChangeRefusal.ConfigurationNotFoundMessage));
                return null;
            }
            if (!string.IsNullOrWhiteSpace(input.Name) && !HeaderLookup.NameEquals(byId.Name, input.Name))
            {
                refusals.Add(ChangeRefusal.Invalid($"name '{input.Name}' and id '{input.Id}' refer to different configurations; call again with only the id"));
                return null;
            }
            return byId;
        }

        var matches = HeaderLookup.Named(snapshot.Headers, input.Name!);
        switch (matches.Count)
        {
            case 0:
                refusals.Add(ChangeRefusal.Invalid(ChangeRefusal.ConfigurationNotFoundMessage));
                return null;
            case 1:
                return matches[0];
            default:
                refusals.Add(ChangeRefusal.Invalid(HeaderLookup.SeveralMatch(input.Name!, matches)));
                return null;
        }
    }

    /// <summary>
    /// Why a create or rename name cannot be stored or referenced; <c>null</c> when it can. <c>ConfigurationHeaders.Name</c>
    /// is NVARCHAR(<see cref="MaxNameLength"/>); a name with <c>#</c> cannot be referenced (<c>$ref:A#B#</c> reads header
    /// <c>A</c>), a <c>"</c> ends a whole-value reference, and control characters have no place in a name.
    /// </summary>
    private static string? NameProblem(string name)
    {
        if (name.Length > MaxNameLength)
            return $"newName must be at most {MaxNameLength} characters";
        if (name.Any(c => c == '#' || c == '"' || char.IsControl(c)))
            return "newName must not contain '#', '\"' or control characters";
        return null;
    }

    private static void CheckJson(string? json, string label, List<ChangeRefusal> refusals)
    {
        JToken token;
        try
        {
            token = JToken.Parse(json ?? string.Empty);
        }
        catch (JsonException ex)
        {
            refusals.Add(ChangeRefusal.Invalid($"{label}: json is not valid JSON ({ex.Message})"));
            return;
        }

        if (token is not JObject)
            refusals.Add(ChangeRefusal.Invalid($"{label}: json must be a JSON object"));
    }

    /// <summary>Application or environment ids for names or ids (id first, then case-insensitive name); distinct, in input order.</summary>
    private static List<string> Resolve(IReadOnlyList<string>? given, string label, string kind, IEnumerable<(string Id, string Name)> known,
        List<ChangeRefusal> refusals)
    {
        var all = known.ToList();
        var ids = new List<string>();
        if (given == null || given.Count == 0)
        {
            refusals.Add(ChangeRefusal.Invalid($"{label}: needs at least one {kind}"));
            return ids;
        }

        foreach (var value in given)
        {
            var match = all.FirstOrDefault(k => string.Equals(k.Id, value, StringComparison.OrdinalIgnoreCase));
            if (match.Id == null)
            {
                var byName = all.Where(k => HeaderLookup.NameEquals(k.Name, value ?? string.Empty)).ToList();
                if (byName.Count > 1)
                {
                    refusals.Add(ChangeRefusal.Invalid(
                        $"{kind} name '{value}' matches several {kind}s: {string.Join(", ", byName.Select(k => k.Id))}; call again with the id"));
                    continue;
                }
                match = byName.FirstOrDefault();
            }
            if (match.Id == null)
            {
                refusals.Add(ChangeRefusal.Invalid($"unknown {kind} '{value}'; call list_{kind}s"));
                continue;
            }
            if (!ids.Contains(match.Id, StringComparer.OrdinalIgnoreCase))
                ids.Add(match.Id);
        }

        return ids;
    }
}
