using FYI.Managers.Database;
using Npgsql;

namespace tests.Database;

/// <summary>
/// Connection configuration parsing and fallback rules exercised without opening a connection.
/// </summary>
[TestClass]
public sealed class DatabaseConfigurationTests
{
    /// <summary>
    /// Supplies an unusable fallback URI alongside a valid connection string to verify configuration
    /// precedence.
    /// </summary>
    [TestMethod]
    public void ExplicitConnectionStringTakesPrecedence()
    {
        var result = new NpgsqlConnectionStringBuilder(DatabaseConfiguration.CreateConnectionString(
            "Host=localhost;Port=55433;Database=gyi;Username=test", "not a database URI"));
        Assert.AreEqual("localhost", result.Host);
        Assert.AreEqual(55433, result.Port);
        Assert.AreEqual("gyi", result.Database);
        Assert.AreEqual("test", result.Username);
    }

    /// <summary>
    /// Checks URL decoding, the default port, the TLS mode, and timeouts with an absent or blank explicit
    /// setting.
    /// </summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow(" ")]
    public void DecodesUrlAndUsesTheDefaultPort(string? connectionString)
    {
        var result = new NpgsqlConnectionStringBuilder(DatabaseConfiguration.CreateConnectionString(connectionString,
            "postgresql://test%40local:example%3Apass@db.example.test/gyi%20test"));
        Assert.AreEqual("test@local", result.Username);
        Assert.AreEqual("example:pass", result.Password);
        Assert.AreEqual("gyi test", result.Database);
        Assert.AreEqual(5432, result.Port);
        Assert.AreEqual(SslMode.Require, result.SslMode);
        Assert.AreEqual(15, result.Timeout);
        Assert.AreEqual(15, result.CommandTimeout);
    }

    /// <summary>
    /// Varies both the host and the port to check that the pooling override is scoped to the Supabase
    /// transaction pooler.
    /// </summary>
    [TestMethod]
    [DataRow("db.pooler.supabase.com", 6543, false)]
    [DataRow("db.pooler.supabase.com", 5432, true)]
    [DataRow("db.example.test", 6543, true)]
    public void DisablesClientPoolingOnlyForTransactionPooler(string host, int port, bool expected)
    {
        var result = new NpgsqlConnectionStringBuilder(DatabaseConfiguration.CreateConnectionString(null,
            $"postgres://test:example@{host}:{port}/gyi"));
        Assert.AreEqual(port, result.Port);
        Assert.AreEqual(expected, result.Pooling);
    }

    /// <summary>
    /// Checks that incomplete, unsupported, or absent fallback values fail configuration parsing.
    /// </summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("db.example.test")]
    [DataRow("https://test:example@db.example.test/gyi")]
    [DataRow("postgres://test@db.example.test/gyi")]
    [DataRow("postgres://test:example@db.example.test/")]
    public void RejectsIncompleteOrUnsupportedUrls(string? url) =>
        Assert.ThrowsExactly<FormatException>(() => DatabaseConfiguration.CreateConnectionString(null, url));

    /// <summary>
    /// Verifies that a malformed explicit setting surfaces its own configuration error even when the fallback
    /// URI is valid.
    /// </summary>
    [TestMethod]
    public void RejectsInvalidExplicitConnectionStringEvenWithValidFallback() =>
        Assert.ThrowsExactly<FormatException>(() => DatabaseConfiguration.CreateConnectionString(
            "not a connection string", "postgres://test:example@db.example.test/gyi"));
}
