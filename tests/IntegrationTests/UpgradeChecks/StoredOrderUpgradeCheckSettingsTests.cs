#nullable enable

using System.Collections.Generic;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.UpgradeChecks;

public class StoredOrderUpgradeCheckSettingsTests
{
    private static System.Func<string, string?> Variables(params (string Name, string Value)[] set)
    {
        var values = new Dictionary<string, string>();
        foreach (var (name, value) in set)
        {
            values[name] = value;
        }
        return name => values.TryGetValue(name, out var value) ? value : null;
    }

    [Fact]
    public void NoReaderVariablesNamesTheManifestVariableAsMissing()
    {
        var missing = StoredOrderUpgradeCheckSettings.FindMissingVariable(Variables());

        Assert.Equal(StoredOrderUpgradeCheckSettings.ManifestVariable, missing);
    }

    [Fact]
    public void BlankConnectionVariableIsNamedAsMissing()
    {
        var missing = StoredOrderUpgradeCheckSettings.FindMissingVariable(Variables(
            (StoredOrderUpgradeCheckSettings.ManifestVariable, "manifest.json"),
            (StoredOrderUpgradeCheckSettings.ConnectionVariable, " ")));

        Assert.Equal(StoredOrderUpgradeCheckSettings.ConnectionVariable, missing);
    }

    [Fact]
    public void BothReaderVariablesSetLeavesNothingMissing()
    {
        var missing = StoredOrderUpgradeCheckSettings.FindMissingVariable(Variables(
            (StoredOrderUpgradeCheckSettings.ManifestVariable, "manifest.json"),
            (StoredOrderUpgradeCheckSettings.ConnectionVariable, "Server=sql")));

        Assert.Null(missing);
    }

    [Fact]
    public void RequiredVariableSetMakesTheCheckRequired()
    {
        Assert.True(StoredOrderUpgradeCheckSettings.IsRequired(Variables((StoredOrderUpgradeCheckSettings.RequiredVariable, "1"))));
        Assert.False(StoredOrderUpgradeCheckSettings.IsRequired(Variables()));
    }

    [Fact]
    public void DotNet6WriterRuntimeIsAccepted()
    {
        Assert.Null(StoredOrderUpgradeCheckSettings.DescribeWrongRuntime(".NET 6.0.36"));
    }

    [Theory]
    [InlineData(".NET 10.0.0")]
    [InlineData(".NET 60.0.0")]
    [InlineData(".NET Core 3.1.32")]
    public void OtherWriterRuntimeIsRejectedWithItsName(string writerRuntime)
    {
        var reason = StoredOrderUpgradeCheckSettings.DescribeWrongRuntime(writerRuntime);

        Assert.NotNull(reason);
        Assert.Contains(writerRuntime, reason);
        Assert.Contains("did not run on .NET 6", reason);
    }
}
