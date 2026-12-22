using System;
using System.IO;
using System.Linq;
using System.Text;

namespace CodeAstrogator.Core.EditReview
{
    /// <summary>
    /// A file's content as the end-of-turn review needs it: the text to diff <b>and</b> the original bytes with their
    /// encoding, so a revert restores the file exactly (BOM, UTF-16, an ANSI file with umlauts) instead of a
    /// UTF-8 re-encoding of its text. Also knows whether the file existed at all — an existing empty file is not a
    /// file Claude created.
    /// </summary>
    public sealed class TurnFileContent
    {
        public bool Exists { get; }
        public byte[] Bytes { get; }
        public string Text { get; }
        private readonly Encoding _encoding; // strict: throws instead of replacing characters
        private readonly int _preamble;

        /// <summary>"There is no such file" (a file Claude creates).</summary>
        public static readonly TurnFileContent Missing =
            new TurnFileContent(false, Array.Empty<byte>(), "", StrictUtf8, 0);

        private static Encoding StrictUtf8 => new UTF8Encoding(false, throwOnInvalidBytes: true);

        private TurnFileContent(bool exists, byte[] bytes, string text, Encoding encoding, int preamble)
        {
            Exists = exists;
            Bytes = bytes;
            Text = text;
            _encoding = encoding;
            _preamble = preamble;
        }

        /// <summary>Reads the file; <see cref="Missing"/> when it does not exist. Throws when it is unreadable.</summary>
        public static TurnFileContent Read(string path) =>
            File.Exists(path) ? FromBytes(File.ReadAllBytes(path)) : Missing;

        public static TurnFileContent FromBytes(byte[] bytes)
        {
            // UTF-32 LE before UTF-16 LE: its BOM starts with the same two bytes
            foreach (var enc in new Encoding[]
            {
                new UTF8Encoding(true, true), new UTF32Encoding(false, true, true),
                new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true),
            })
            {
                var bom = enc.GetPreamble();
                if (bytes.Length < bom.Length || !bom.SequenceEqual(bytes.Take(bom.Length)))
                    continue;
                try { return new TurnFileContent(true, bytes, enc.GetString(bytes, bom.Length, bytes.Length - bom.Length), enc, bom.Length); }
                catch (ArgumentException) { break; } // a BOM, but not valid in that encoding → ANSI below
            }
            try { return new TurnFileContent(true, bytes, StrictUtf8.GetString(bytes), StrictUtf8, 0); }
            catch (ArgumentException) { /* not UTF-8 */ }
            // No BOM and not valid UTF-8 → the system's ANSI code page, like Visual Studio reads it.
            var ansi = Encoding.GetEncoding(Encoding.Default.CodePage,
                EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
            return new TurnFileContent(true, bytes, ansi.GetString(bytes), ansi, 0);
        }

        public bool SameBytes(TurnFileContent other) =>
            Exists == other.Exists && Bytes.Length == other.Bytes.Length && Bytes.SequenceEqual(other.Bytes);

        /// <summary><paramref name="text"/> in this file's encoding (with its BOM); null when the encoding cannot
        /// express it.</summary>
        internal byte[]? TryEncode(string text)
        {
            try
            {
                var body = _encoding.GetBytes(text);
                return _preamble == 0 ? body : _encoding.GetPreamble().Concat(body).ToArray();
            }
            catch (EncoderFallbackException)
            {
                return null;
            }
        }
    }

    public enum TurnRevertOutcome
    {
        Done,
        /// <summary>The file is not what the review was built from (edited since) — nothing was written.</summary>
        ChangedSince,
        /// <summary>The write or delete failed (locked, read-only …) — the file is as it was.</summary>
        Failed,
    }

    /// <summary>Writes a decided end-of-turn review back to a file that is not open in the review editor.</summary>
    public static class TurnFileRevert
    {
        /// <param name="finalText">The accepted/rejected reconstruction; null = everything rejected, i.e. the exact
        /// original (a file Claude created is deleted).</param>
        public static TurnRevertOutcome Apply(string path, TurnFileContent baseline, TurnFileContent current,
            string? finalText, out string? error)
        {
            error = null;
            try
            {
                if (!TurnFileContent.Read(path).SameBytes(current))
                    return TurnRevertOutcome.ChangedSince;
                if (finalText == null)
                {
                    if (baseline.Exists)
                        File.WriteAllBytes(path, baseline.Bytes);
                    else
                        File.Delete(path);
                }
                else if (finalText != current.Text) // everything kept → the file already is the result
                {
                    // The project's own encoding first. Only text it cannot express (Claude's write turned an ANSI
                    // file into UTF-8 and added such a character) keeps the encoding the file has now.
                    File.WriteAllBytes(path, (baseline.Exists ? baseline.TryEncode(finalText) : null)
                        ?? current.TryEncode(finalText)
                        ?? new UTF8Encoding(false).GetBytes(finalText));
                }
                return TurnRevertOutcome.Done;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                || ex is System.Security.SecurityException)
            {
                error = ex.Message;
                return TurnRevertOutcome.Failed;
            }
        }
    }
}
