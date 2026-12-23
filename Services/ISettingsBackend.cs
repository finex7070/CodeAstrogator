using System;

namespace CodeAstrogator.Services
{
    /// <summary>Where <see cref="AstrogatorSettingsStore"/> keeps its values: Visual Studio's settings store or the
    /// standalone app's JSON file. Several windows write to the same place, so reads show what is saved now.</summary>
    internal interface ISettingsBackend
    {
        /// <summary>Picks up what other windows have saved.</summary>
        void Refresh();

        /// <summary>Runs <paramref name="write"/> (which may also read) and saves what it set.</summary>
        void Update(Action write);

        bool Exists(string name);
        string GetString(string name, string fallback);
        bool GetBool(string name, bool fallback);
        int GetInt(string name, int fallback);

        /// <summary>Only inside <see cref="Update"/>.</summary>
        void SetString(string name, string value);
        void SetBool(string name, bool value);
        void SetInt(string name, int value);
    }
}
