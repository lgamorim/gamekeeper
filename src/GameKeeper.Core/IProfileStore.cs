namespace GameKeeper.Core;

/// <summary>Reads the user's saved <see cref="SyncProfile"/> definitions.</summary>
public interface IProfileStore
{
    /// <summary>Where the profiles are read from, so messages can point the user at it.</summary>
    string Location { get; }

    /// <summary>Loads every configured profile.</summary>
    /// <returns>
    /// The profiles, empty if none are configured, with warnings about anything ignored.
    /// </returns>
    /// <exception cref="InvalidDataException">The configuration exists but is not valid.</exception>
    /// <exception cref="IOException">
    /// The configuration could not be read, or a file that must exist is missing.
    /// </exception>
    ProfileConfiguration LoadAll();
}
