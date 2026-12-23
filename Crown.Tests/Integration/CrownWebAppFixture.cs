namespace Crown.Tests.Integration;

/// <summary>API + Web в одном процессе, без Docker и живого Postgres.</summary>
public sealed class CrownWebAppFixture : IDisposable
{
    public CrownApiFactory Api { get; } = new();

    public CrownWebFactory Web { get; }

    public CrownWebAppFixture()
    {
        // Хост API поднимаем до Web: иначе CreateHandler ещё не к чему привязать.
        _ = Api.Services;
        Web = new CrownWebFactory(Api);
    }

    public void Dispose()
    {
        Web.Dispose();
        Api.Dispose();
    }
}
