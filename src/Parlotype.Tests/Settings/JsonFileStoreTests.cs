using Microsoft.Extensions.Logging.Abstractions;
using Parlotype.Platform.Settings;
using Xunit;

namespace Parlotype.Tests.Settings;

/// <summary>
/// Exercises the JSON key-value persistence shared by <c>JsonSettingsService</c>
/// and <c>JsonWindowStateService</c> (ADR-040), using a temp-file-backed subclass
/// so the tests never touch the real user's local app data.
/// </summary>
public class JsonFileStoreTests
{
    private sealed class TestFileStore : JsonFileStore
    {
        public TestFileStore(string path) : base(path, NullLogger.Instance)
        {
        }

        public Task<T?> GetAsync<T>(string key) => GetCoreAsync<T>(key, default);
        public Task SetAsync<T>(string key, T value) => SetCoreAsync(key, value, default);
    }

    private static string TempPath() => Path.Combine(Path.GetTempPath(), $"parlotype-test-{Guid.NewGuid()}.json");

    [Fact]
    public async Task SetThenGet_RoundTripsValue()
    {
        var path = TempPath();
        try
        {
            var store = new TestFileStore(path);
            await store.SetAsync("greeting", "hello");

            Assert.Equal("hello", await store.GetAsync<string>("greeting"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Get_MissingKey_ReturnsDefault()
    {
        var path = TempPath();
        try
        {
            var store = new TestFileStore(path);

            Assert.Null(await store.GetAsync<string>("does-not-exist"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TwoStores_WithDifferentPaths_DoNotShareState()
    {
        var pathA = TempPath();
        var pathB = TempPath();
        try
        {
            var storeA = new TestFileStore(pathA);
            var storeB = new TestFileStore(pathB);

            await storeA.SetAsync("key", "from-a");

            Assert.Equal("from-a", await storeA.GetAsync<string>("key"));
            Assert.Null(await storeB.GetAsync<string>("key"));
            Assert.True(File.Exists(pathA));
            Assert.False(File.Exists(pathB));
        }
        finally
        {
            File.Delete(pathA);
            File.Delete(pathB);
        }
    }

    [Fact]
    public async Task SetThenGet_RoundTripsStructValue()
    {
        var path = TempPath();
        try
        {
            var store = new TestFileStore(path);
            await store.SetAsync("position", new WindowPositionForTest(300, 200));

            var result = await store.GetAsync<WindowPositionForTest?>("position");

            Assert.Equal(new WindowPositionForTest(300, 200), result);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// A value whose JSON shape does not match the requested type reads as "not
    /// set" instead of throwing into the caller (ADR-078): a hand-edited file must
    /// not be able to take the app down.
    /// </summary>
    [Theory]
    [InlineData("""{ "key": 8080 }""")]
    [InlineData("""{ "key": true }""")]
    [InlineData("""{ "key": { "nested": 1 } }""")]
    [InlineData("""{ "key": [1, 2] }""")]
    public async Task Get_ValueOfWrongJsonType_ReturnsDefault(string json)
    {
        var path = TempPath();
        try
        {
            await File.WriteAllTextAsync(path, json);
            var store = new TestFileStore(path);

            Assert.Null(await store.GetAsync<string>("key"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Get_StructFromWrongJsonType_ReturnsDefault()
    {
        var path = TempPath();
        try
        {
            await File.WriteAllTextAsync(path, """{ "position": "top-left", "flag": "yes" }""");
            var store = new TestFileStore(path);

            Assert.Null(await store.GetAsync<WindowPositionForTest?>("position"));
            Assert.False(await store.GetAsync<bool>("flag"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Get_ValueOfWrongJsonType_LeavesOtherKeysReadableAndFileIntact()
    {
        var path = TempPath();
        try
        {
            const string json = """{ "bad": 8080, "good": "hello" }""";
            await File.WriteAllTextAsync(path, json);
            var store = new TestFileStore(path);

            Assert.Null(await store.GetAsync<string>("bad"));
            Assert.Equal("hello", await store.GetAsync<string>("good"));
            Assert.Equal(json, await File.ReadAllTextAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private readonly record struct WindowPositionForTest(int X, int Y);
}
