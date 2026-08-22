namespace GameKeeper.Core;

/// <summary>Reads the user's saved <see cref="SyncProfile"/> definitions.</summary>
public interface IProfileStore
{
    /// <summary>Loads every configured profile.</summary>
    /// <returns>The profiles, or an empty list if none are configured.</returns>
    /// <exception cref="InvalidDataException">The configuration exists but is not valid.</exception>
    IReadOnlyList<SyncProfile> LoadAll();
}
