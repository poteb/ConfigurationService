using System.Text.RegularExpressions;
using pote.Config.Admin.Api.Mappers;
using pote.Config.Admin.Api.Model;
using pote.Config.Admin.Api.Model.DependencyGraph;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.DataProvider.Interfaces;

namespace pote.Config.Admin.Api.Services;

public interface IDependencyGraphService
{
    Task<DependencyGraphResponse> GetDependencyGraphAsync(CancellationToken cancellationToken);
}

public class DependencyGraphService : IDependencyGraphService
{
    private readonly IAdminDataProvider _adminDataProvider;
    private readonly ISecretDataAccess _secretDataAccess;
    private readonly ILogger<DependencyGraphService> _logger;
    public const string CacheName = "dependencyGraph";
    private const string RefPattern = "\\$ref:(?<ref>[^#]*)#";

    public DependencyGraphService(IAdminDataProvider adminDataProvider, ISecretDataAccess secretDataAccess, ILogger<DependencyGraphService> logger)
    {
        _adminDataProvider = adminDataProvider;
        _secretDataAccess = secretDataAccess;
        _logger = logger;
    }

    public async Task<DependencyGraphResponse> GetDependencyGraphAsync(CancellationToken cancellationToken)
    {
        var parser = new Parser.Parser(_adminDataProvider);
        var graph = new DependencyGraphResponse();

        var environments = await _adminDataProvider.GetEnvironments(cancellationToken);
        var applications = await _adminDataProvider.GetApplications(cancellationToken);
        var configurationHeadersDb = await _adminDataProvider.GetAllConfigurationHeaders(cancellationToken);
        // A soft-deleted section is never resolved, so its references are not usages.
        foreach (var header in configurationHeadersDb)
            header.Configurations = header.Configurations.Where(c => !c.Deleted).ToList();
        var configurationHeadersApi = ConfigurationMapper.ToApi(configurationHeadersDb, applications, environments);

        parser.TrackingAction = (from, to) =>
        {
            var fromVertex = graph.Vertices.FirstOrDefault(v => v.Id == from);
            var toVertex = graph.Vertices.FirstOrDefault(v => v.Id == to);
            if (fromVertex != null && toVertex != null)
            {
                graph.Edges.Add(new Edge(fromVertex.Id, toVertex.Id, fromVertex.Name, toVertex.Name));
            }
        };

        var referenceMap = GetReferenceMap(configurationHeadersApi);

        foreach (var application in applications)
        {
            graph.Vertices.Add(new Vertex(application.ToApi().Id, application.Name, typeof(Application).ToString()));
        }

        foreach (var environment in environments)
        {
            graph.Vertices.Add(new Vertex(environment.ToApi().Id, environment.Name, typeof(Model.Environment).ToString()));
        }

        foreach (var header in configurationHeadersDb)
        {
            var vertex = new Vertex(header.Id, header.Name, typeof(Configuration).ToString());
            graph.Vertices.Add(vertex);

            var headerApplications = header.Configurations.SelectMany(c => c.Applications).Distinct();
            var headerEnvironments = header.Configurations.SelectMany(c => c.Environments).Distinct();

            foreach (var headerApplication in headerApplications)
            {
                var toVertex = graph.Vertices.FirstOrDefault(v => v.Id == headerApplication);
                if (toVertex == null) continue;
                var edge = new Edge(vertex.Id, toVertex.Id, vertex.Name, toVertex.Name);
                vertex.Edges.Add(edge.Id);
                toVertex.Edges.Add(edge.Id);
                graph.Edges.Add(edge);
            }
            
            foreach (var headerEnvironment in headerEnvironments)
            {
                var toVertex = graph.Vertices.FirstOrDefault(v => v.Id == headerEnvironment);
                if (toVertex == null) continue;
                var edge = new Edge(vertex.Id, toVertex.Id, vertex.Name, toVertex.Name);
                vertex.Edges.Add(edge.Id);
                toVertex.Edges.Add(edge.Id);
                graph.Edges.Add(edge);
            }
        }

        // Has to loop again so that all vertices are added to the graph
        foreach (var header in configurationHeadersDb)
        {
            var vertex = graph.Vertices.First(v => v.Id == header.Id);
            
            foreach (var pair in referenceMap.Where(r => r.Key.Id == header.Id))
            {
                var toVertex = graph.Vertices.First(v => v.Id == pair.Value.Id);
                var edge = new Edge(vertex.Id, toVertex.Id, vertex.Name, toVertex.Name);
                vertex.Edges.Add(edge.Id);
                toVertex.Edges.Add(edge.Id);
                graph.Edges.Add(edge);
            }
        }

        await AddSecrets(graph, configurationHeadersDb, cancellationToken);

        return graph;
    }

    /// <summary>
    /// Adds the secrets and one edge per configuration and secret it refers to. A secret gets no edges to its own
    /// applications and environments: the client shows each edge to those as a configuration that uses them.
    /// </summary>
    private async Task AddSecrets(DependencyGraphResponse graph, List<DbModel.ConfigurationHeader> headers, CancellationToken cancellationToken)
    {
        // Names and ids only: a secret value is never read into the graph.
        var secrets = await _secretDataAccess.GetSecretIdsAndNames(cancellationToken);
        var secretVertices = secrets.Select(s => new Vertex(s.Id, s.Name, typeof(Secret).ToString())).ToList();
        var secretsByName = secretVertices.ToLookup(v => SecretReferences.NameKey(v.Name), SecretReferences.NameComparer);
        graph.Vertices.AddRange(secretVertices);

        foreach (var header in headers)
        {
            var vertex = graph.Vertices.First(v => v.Id == header.Id);
            var names = new HashSet<string>(SecretReferences.NameComparer);
            foreach (var section in header.Configurations)
            {
                var sectionNames = SecretReferences.NamesIn(section.Json);
                if (sectionNames == null)
                    // Without the parse error: its text can hold content of the section.
                    _logger.LogWarning("Section {SectionId} of configuration {HeaderId} is not valid JSON; its secret references are not in the dependency graph", section.Id, header.Id);
                else
                    names.UnionWith(sectionNames);
            }

            foreach (var secretVertex in names.SelectMany(name => secretsByName[name]))
            {
                var edge = new Edge(vertex.Id, secretVertex.Id, vertex.Name, secretVertex.Name);
                vertex.Edges.Add(edge.Id);
                secretVertex.Edges.Add(edge.Id);
                graph.Edges.Add(edge);
            }
        }
    }

    /// <summary>Creates a list of key value pairs of configuration header and the configuration header it references.</summary>
    public List<KeyValuePair<ConfigurationHeader, ConfigurationHeader>> GetReferenceMap(List<ConfigurationHeader> headers)
    {
        var pairs = new List<KeyValuePair<ConfigurationHeader, ConfigurationHeader>>();
        foreach (var header in headers)
        {
            foreach (var configuration in header.Configurations)
            {
                var matches = Regex.Matches(configuration.Json, RefPattern).Cast<Match>();
                foreach (var match in matches)
                {
                    var refName = match.Groups[1].Value;
                    var targetHeader = headers.FirstOrDefault(h => h.Name == refName);
                    if (targetHeader == null) continue;
                    if (pairs.Any(p => p.Key.Id == header.Id && p.Value.Id == targetHeader.Id)) continue;
                    pairs.Add(new KeyValuePair<ConfigurationHeader, ConfigurationHeader>(header, targetHeader));
                }
            }
        }

        return pairs;
    }
}