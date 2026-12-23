using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CodeAstrogator.Standalone
{
    /// <summary>
    /// The program that opens a source file from the chat. The setting is a command line with <c>{file}</c>,
    /// <c>{line}</c> and <c>{column}</c>; empty = Visual Studio Code when it is installed, else Notepad.
    /// <para>The path comes from an answer of the model, so nothing goes through a shell: the program is started
    /// directly with separate arguments, and batch files (which cmd.exe would interpret) are refused.</para>
    /// </summary>
    internal static class EditorCommand
    {
        private const string CodeArguments = " --goto \"{file}:{line}:{column}\"";

        /// <summary>The program and its arguments. Throws with a readable reason when the setting is unusable.</summary>
        public static (string Exe, List<string> Arguments) Build(string? setting, string path, int line, int column,
            Func<string, bool>? exists = null)
        {
            exists ??= File.Exists;
            var parts = Split(string.IsNullOrWhiteSpace(setting) ? Default(exists) : setting!);
            if (parts.Count == 0)
                throw new InvalidOperationException("the editor command in the settings is empty");
            var exe = Environment.ExpandEnvironmentVariables(parts[0]);
            var type = Path.GetExtension(exe).ToLowerInvariant();
            if (type != ".exe")
                throw new InvalidOperationException("the editor in the settings must be an .exe: " + exe);
            if (Path.IsPathRooted(exe) && !exists(exe))
                throw new InvalidOperationException("the editor in the settings was not found: " + exe);

            string Fill(string part) => part
                .Replace("{line}", Math.Max(1, line).ToString())
                .Replace("{column}", Math.Max(1, column).ToString())
                .Replace("{file}", path); // last: a path may contain "{line}"
            var arguments = parts.Skip(1).Select(Fill).ToList();
            if (!parts.Any(p => p.Contains("{file}")))
                arguments.Add(path);
            return (exe, arguments);
        }

        private static string Default(Func<string, bool> exists)
        {
            foreach (var folder in new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            })
            {
                var code = Path.Combine(folder, "Microsoft VS Code", "Code.exe");
                if (exists(code))
                    return "\"" + code + "\"" + CodeArguments;
            }
            return "\"" + Path.Combine(Environment.SystemDirectory, "notepad.exe") + "\" \"{file}\"";
        }

        /// <summary>Splits at blanks outside of quotes; the quotes go away.</summary>
        internal static List<string> Split(string command)
        {
            var parts = new List<string>();
            var part = new StringBuilder();
            bool quoted = false, any = false;
            foreach (var c in command.Trim())
            {
                if (c == '"')
                {
                    quoted = !quoted;
                    any = true;
                }
                else if (char.IsWhiteSpace(c) && !quoted)
                {
                    if (any)
                        parts.Add(part.ToString());
                    part.Clear();
                    any = false;
                }
                else
                {
                    part.Append(c);
                    any = true;
                }
            }
            if (any)
                parts.Add(part.ToString());
            return parts;
        }
    }
}
