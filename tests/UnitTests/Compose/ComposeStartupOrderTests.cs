using YamlDotNet.RepresentationModel;
using Xunit;

namespace Microsoft.eShopWeb.UnitTests.Compose;

/// <summary>
/// CI never starts the Compose stack, so these tests read the Compose files to keep the
/// startup order in place: both apps wait for a SQL Server login, and only Web seeds.
/// </summary>
public class ComposeStartupOrderTests
{
    private const string WebService = "eshopwebmvc";
    private const string PublicApiService = "eshoppublicapi";
    private const string SqlServerService = "sqlserver";
    private const string SeedingModeVariable = "DatabaseSeeding__Mode";

    private static readonly YamlMappingNode ComposeServices = LoadServices("docker-compose.yml");
    private static readonly YamlMappingNode OverrideServices = LoadServices("docker-compose.override.yml");

    [Fact]
    public void SqlServerHealthcheckLogsInWithSqlcmdTrustingTheCertificate()
    {
        var sqlServer = Mapping(ComposeServices, SqlServerService);
        Assert.True(HasKey(sqlServer, "healthcheck"), "sqlserver defines no healthcheck.");

        var testCommand = string.Join(" ", Sequence(Mapping(sqlServer, "healthcheck"), "test")
            .Children.Select(node => Assert.IsType<YamlScalarNode>(node).Value));

        Assert.Contains("/opt/mssql-tools18/bin/sqlcmd", testCommand);
        Assert.Contains("-C", testCommand.Split(' '));
    }

    [Fact]
    public void SqlServerHealthcheckRunsAQueryAsSaAndFailsOnSqlErrors()
    {
        var testCommand = string.Join(" ", Sequence(Mapping(Mapping(ComposeServices, SqlServerService), "healthcheck"), "test")
            .Children.Select(node => Assert.IsType<YamlScalarNode>(node).Value));
        var arguments = testCommand.Split(' ');

        Assert.Contains("SQLCMDPASSWORD=\"$$MSSQL_SA_PASSWORD\"", testCommand);
        Assert.Contains("-U sa", testCommand);
        Assert.Contains("-Q \"SELECT 1\"", testCommand);
        Assert.Contains("-b", arguments);
        Assert.DoesNotContain("-P", arguments);
    }

    [Theory]
    [InlineData(WebService)]
    [InlineData(PublicApiService)]
    public void AppWaitsForHealthySqlServer(string service)
    {
        var dependsOn = Mapping(Mapping(ComposeServices, service), "depends_on");

        var condition = Scalar(Mapping(dependsOn, SqlServerService), "condition");

        Assert.Equal("service_healthy", condition);
    }

    [Theory]
    [InlineData(WebService, PublicApiService)]
    [InlineData(PublicApiService, WebService)]
    public void AppDoesNotDependOnTheOtherApp(string service, string otherService)
    {
        var dependsOn = Mapping(Mapping(ComposeServices, service), "depends_on");

        Assert.False(HasKey(dependsOn, otherService),
            $"{service} depends on {otherService}, so one app's start would block the other.");
    }

    [Fact]
    public void PublicApiWaitsForTheSeedInsteadOfRunningIt()
    {
        var environment = EnvironmentEntries(Mapping(ComposeServices, PublicApiService));

        Assert.Contains($"{SeedingModeVariable}=WaitForSeedThenServe", environment);
    }

    [Fact]
    public void WebSeedsAndRecordsCompletionForThePublicApi()
    {
        var web = Mapping(ComposeServices, WebService);
        var environment = EnvironmentEntries(web).Concat(EnvironmentEntries(Mapping(OverrideServices, WebService)));

        Assert.Equal(
            new[] { $"{SeedingModeVariable}=SeedForWaitingHostsThenServe" },
            environment.Where(entry => entry.StartsWith(SeedingModeVariable + "=", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(WebService)]
    [InlineData(PublicApiService)]
    [InlineData(SqlServerService)]
    public void OverrideDefinesNoStartupOrder(string service)
    {
        if (!HasKey(OverrideServices, service))
        {
            return;
        }

        var overrideService = Mapping(OverrideServices, service);
        Assert.False(HasKey(overrideService, "depends_on"), $"The override sets depends_on for {service}.");
        Assert.False(HasKey(overrideService, "healthcheck"), $"The override sets a healthcheck for {service}.");
    }

    [Theory]
    [InlineData(WebService)]
    [InlineData(PublicApiService)]
    public void OverrideKeepsDockerEnvironmentAndRequiredSigningKey(string service)
    {
        var environment = EnvironmentEntries(Mapping(OverrideServices, service));

        Assert.Contains("ASPNETCORE_ENVIRONMENT=Docker", environment);
        Assert.Contains(environment, entry =>
            entry.StartsWith("Authentication__JwtSigningKey=${ESHOP_JWT_SIGNING_KEY:?", StringComparison.Ordinal));
    }

    private static YamlMappingNode LoadServices(string fileName)
    {
        var yaml = new YamlStream();
        using (var reader = new StreamReader(Path.Combine(FindRepositoryRoot(), fileName)))
        {
            yaml.Load(reader);
        }

        return Mapping((YamlMappingNode)yaml.Documents[0].RootNode, "services");
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "eShopOnWeb.sln")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"No eShopOnWeb.sln found above {AppContext.BaseDirectory}.");
    }

    private static YamlMappingNode Mapping(YamlMappingNode parent, string key) =>
        Assert.IsType<YamlMappingNode>(Child(parent, key));

    private static YamlSequenceNode Sequence(YamlMappingNode parent, string key) =>
        Assert.IsType<YamlSequenceNode>(Child(parent, key));

    private static string? Scalar(YamlMappingNode parent, string key) =>
        Assert.IsType<YamlScalarNode>(Child(parent, key)).Value;

    private static YamlNode Child(YamlMappingNode parent, string key)
    {
        var keyNode = new YamlScalarNode(key);
        Assert.True(parent.Children.ContainsKey(keyNode), $"Missing '{key}'.");
        return parent.Children[keyNode];
    }

    private static bool HasKey(YamlMappingNode parent, string key) =>
        parent.Children.ContainsKey(new YamlScalarNode(key));

    private static IReadOnlyList<string> EnvironmentEntries(YamlMappingNode service) =>
        HasKey(service, "environment")
            ? Sequence(service, "environment").Children
                .Select(entry => Assert.IsType<YamlScalarNode>(entry).Value ?? string.Empty)
                .ToList()
            : [];
}
