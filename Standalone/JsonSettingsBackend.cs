using System;
using System.IO;
using System.Threading;
using CodeAstrogator.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CodeAstrogator.Standalone
{
    /// <summary>The app's settings as one JSON file. Several windows (processes) share it: a write takes a named lock,
    /// reads the file again and replaces it as a whole.</summary>
    internal sealed class JsonSettingsBackend : ISettingsBackend
    {
        private readonly string _file;
        private readonly string _lockName;
        private JObject _values = new JObject();
        private bool _changed;

        public JsonSettingsBackend(string file)
        {
            _file = file;
            _lockName = @"Local\CodeAstrogator.Settings." + StableHash.Of(file);
        }

        /// <summary>A damaged file is put aside as <c>*.damaged</c> and reported (once — the next read finds none).</summary>
        public void Refresh() => Locked(Load);

        private void Load()
        {
            _values = new JObject();
            if (!File.Exists(_file))
                return;
            try
            {
                _values = JObject.Parse(File.ReadAllText(_file));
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
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".new";
            File.WriteAllText(temp, _values.ToString(Formatting.Indented));
            if (File.Exists(_file))
                File.Replace(temp, _file, null);
            else
                File.Move(temp, _file);
        });

        private void Locked(Action action)
        {
            using var mutex = new Mutex(false, _lockName);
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
