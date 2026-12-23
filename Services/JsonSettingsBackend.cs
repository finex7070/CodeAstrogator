using System;
using System.IO;
using System.Threading;
using CodeAstrogator.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Services
{
    /// <summary>The settings as one JSON file, shared by the extension and the app. Several windows (processes) use it at
    /// once: a write takes a named lock, reads the file again and replaces it as a whole.</summary>
    internal sealed class JsonSettingsBackend : ISettingsBackend
    {
        public static string DefaultFile => Path.Combine(AppInfo.DataDir, "settings.json");

        private readonly string _file;
        private readonly string _lockName;
        private JObject _values = new JObject();
        private bool _changed;

        public JsonSettingsBackend(string file)
        {
            _file = file;
            _lockName = "Settings." + StableHash.Of(file);
        }

        /// <summary>A damaged file is put aside as <c>*.damaged</c> and reported (once — the next read finds none).</summary>
        public void Refresh() => Locked(Load);

        public long Stamp => File.Exists(_file) ? File.GetLastWriteTimeUtc(_file).Ticks : 0;

        private void Load()
        {
            _values = new JObject();
            if (!File.Exists(_file))
                return;
            try
            {
                _values = JObject.Parse(AtomicFile.ReadAllText(_file));
            }
            catch (JsonException ex)
            {
                File.Copy(_file, _file + ".damaged", overwrite: true);
                File.Delete(_file);
                throw new InvalidDataException("The settings file was damaged and is kept as " + _file + ".damaged. " + ex.Message, ex);
            }
        }

        public void Update(Action write) => Locked(() =>
        {
            Load();
            _changed = false;
            write();
            if (!_changed)
                return;
            AtomicFile.WriteAllText(_file, _values.ToString(Formatting.Indented));
        });

        private void Locked(Action action)
        {
            using var mutex = SharedHandles.OpenMutex(_lockName);
            var owned = false;
            try
            {
                try { owned = mutex.WaitOne(TimeSpan.FromSeconds(5)); }
                catch (AbandonedMutexException) { owned = true; } // the other process died; the file is still whole
                if (!owned)
                    throw new TimeoutException("Another window keeps the settings file locked.");
                action();
            }
            finally
            {
                if (owned)
                    mutex.ReleaseMutex();
            }
        }

        public bool Exists(string name) => _values[name] != null;

        public string GetString(string name, string fallback) =>
            _values[name]?.Type == JTokenType.String ? (string)_values[name]! : fallback;

        public bool GetBool(string name, bool fallback) =>
            _values[name]?.Type == JTokenType.Boolean ? (bool)_values[name]! : fallback;

        public int GetInt(string name, int fallback)
        {
            if (_values[name]?.Type != JTokenType.Integer)
                return fallback;
            var value = (long)_values[name]!;
            return value is >= int.MinValue and <= int.MaxValue ? (int)value : fallback;
        }

        public void SetString(string name, string value) => Set(name, value);
        public void SetBool(string name, bool value) => Set(name, value);
        public void SetInt(string name, int value) => Set(name, value);

        private void Set(string name, JToken value)
        {
            _values[name] = value;
            _changed = true;
        }
    }
}
