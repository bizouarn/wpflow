namespace Wpflow.Blazor.E2E;

/// <summary>
///     Closes after each test the pages it opened: left there, they keep a circuit or a runtime active until
///     the end of the class, and take the processor from the classes that run at the same time.
/// </summary>
public abstract class PagesTest(DemoFixture fixture) : IAsyncLifetime
{
    /// <summary>The application and the browser of the class.</summary>
    protected DemoFixture App { get; } = fixture;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => App.CloseContextsAsync();
}
