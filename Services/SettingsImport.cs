using System.Collections.Generic;
using CodeAstrogator.Options;

namespace CodeAstrogator.Services
{
    /// <summary>Brings the settings an extension up to 2.0.2 kept in Visual Studio into the file it now shares with the app.
    /// Once: afterwards the file counts. The app may have been there first — what was set in Visual Studio wins then, and
    /// what was never touched there stays as it is in the file.</summary>
    internal static class SettingsImport
    {
        private const string Done = "ImportedFromVisualStudio";

        public static void Run(ISettingsBackend visualStudio, ISettingsBackend shared) => shared.Update(() =>
        {
            if (shared.GetBool(Done, false))
                return;
            foreach (var option in AstrogatorSettingsStore.ToValues(new AstrogatorOptions()))
            {
                if (!visualStudio.Exists(option.Key))
                    continue;
                switch (option.Value)
                {
                    case bool _: shared.SetBool(option.Key, visualStudio.GetBool(option.Key, false)); break;
                    case int number: shared.SetInt(option.Key, visualStudio.GetInt(option.Key, number)); break;
                    default: shared.SetString(option.Key, visualStudio.GetString(option.Key, "")); break; // also lists
                }
            }
            shared.SetBool(Done, true);
        });
    }
}
