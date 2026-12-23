using System;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Settings;

namespace CodeAstrogator.Services
{
    /// <summary>The classic VS <see cref="WritableSettingsStore"/> (always available in-process, no preview API). Replaces
    /// the Unified Settings in-proc Extensibility API, whose <c>VisualStudioExtensibility</c> service is not proffered in
    /// VS 2026 (see docs/NOTES.md). Up to 2.0.2 the extension kept its settings here; now they are only brought over from
    /// here once (<see cref="SettingsImport"/>) and stay as they were, for whoever goes back to an older version.</summary>
    internal sealed class VsSettingsBackend : ISettingsBackend
    {
        private const string Collection = "CodeAstrogator";
        private readonly WritableSettingsStore _store;

        /// <summary>Must be called on the UI thread.</summary>
        public VsSettingsBackend(IServiceProvider serviceProvider)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _store = new ShellSettingsManager(serviceProvider).GetWritableSettingsStore(SettingsScope.UserSettings);
            EnsureCollection();
        }

        private void EnsureCollection()
        {
            if (!_store.CollectionExists(Collection))
                _store.CreateCollection(Collection);
        }

        public long Stamp => 0;

        public void Refresh() { } // the store always answers with the saved value

        public void Update(Action write)
        {
            EnsureCollection();
            write();
        }

        public bool Exists(string name) => _store.PropertyExists(Collection, name);

        public string GetString(string name, string fallback) =>
            Exists(name) ? _store.GetString(Collection, name, fallback) : fallback;

        public bool GetBool(string name, bool fallback) =>
            Exists(name) ? _store.GetBoolean(Collection, name, fallback) : fallback;

        public int GetInt(string name, int fallback) =>
            Exists(name) ? _store.GetInt32(Collection, name, fallback) : fallback;

        public void SetString(string name, string value) => _store.SetString(Collection, name, value);
        public void SetBool(string name, bool value) => _store.SetBoolean(Collection, name, value);
        public void SetInt(string name, int value) => _store.SetInt32(Collection, name, value);
    }
}
