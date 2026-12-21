using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using WireSockUI.Config;

namespace WireSockUI.Native
{
    internal static class WireguardConfigParser
    {
        private const int MaxDiagnosticTokenCodeUnits = 160;

        // Match wg_config_parser.h. Unicode Trim() can turn an ignored SDK key into a recognized one.
        private static readonly char[] SdkWhitespace = { ' ', '\t', '\n', '\r', '\f', '\v' };

        internal static string TrimSdkWhitespace(string value)
        {
            return value.Trim(SdkWhitespace);
        }

        internal static string EscapeDiagnosticToken(string value)
        {
            if (value == null)
                return "<null>";

            var displayedLength = Math.Min(value.Length, MaxDiagnosticTokenCodeUnits);
            var escaped = new StringBuilder(Math.Min(displayedLength * 2, 320));
            for (var index = 0; index < displayedLength; index++)
            {
                var current = value[index];
                switch (current)
                {
                    case '\\':
                        escaped.Append(@"\\");
                        continue;
                    case '"':
                        escaped.Append("\\\"");
                        continue;
                    case '\0':
                        escaped.Append(@"\0");
                        continue;
                    case '\r':
                        escaped.Append(@"\r");
                        continue;
                    case '\n':
                        escaped.Append(@"\n");
                        continue;
                    case '\t':
                        escaped.Append(@"\t");
                        continue;
                }

                var category = CharUnicodeInfo.GetUnicodeCategory(current);
                if (category == UnicodeCategory.Control ||
                    category == UnicodeCategory.Format ||
                    category == UnicodeCategory.LineSeparator ||
                    category == UnicodeCategory.ParagraphSeparator ||
                    category == UnicodeCategory.Surrogate)
                {
                    escaped.Append(@"\u");
                    escaped.Append(((int)current).ToString("X4", CultureInfo.InvariantCulture));
                }
                else
                {
                    escaped.Append(current);
                }
            }

            if (value.Length > displayedLength)
                escaped.Append('\u2026');

            return escaped.ToString();
        }

        public class Section
        {
            public Dictionary<string, List<string>> KeyValues { get; } =
                new Dictionary<string, List<string>>(StringComparer.Ordinal);

            public bool Contains(string key)
            {
                return KeyValues.ContainsKey(key);
            }

            public List<string> this[string key]
            {
                get => KeyValues.ContainsKey(key) ? KeyValues[key] : new List<string>();
                set => KeyValues[key] = value;
            }
        }

        public class ConfigParser
        {
            private static readonly HashSet<string> MultiValueKeys = new HashSet<string>(StringComparer.Ordinal)
            {
                "Interface\0Address", "Interface\0DNS", "Interface\0PreUp", "Interface\0PostUp",
                "Interface\0PreDown", "Interface\0PostDown", "Peer\0AllowedIPs", "Peer\0AllowedApps",
                "Peer\0DisallowedApps", "Peer\0DisallowedIPs"
            };

            public Dictionary<string, Section> Sections { get; } =
                new Dictionary<string, Section>(StringComparer.Ordinal);

            public ConfigParser(Stream stream)
            {
                ParseConfig(stream);
            }

            private void ParseConfig(Stream stream)
            {
                if (stream == null) throw new ArgumentNullException(nameof(stream));
                if (!stream.CanRead || !stream.CanSeek)
                    throw new ArgumentException("The configuration stream must be readable and seekable.",
                        nameof(stream));

                PrepareUtf8Stream(stream);
                using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), false, 1024, true))
                {
                    Parse(reader);
                }
            }

            private static void PrepareUtf8Stream(Stream stream)
            {
                var prefix = new byte[4];
                var bytesRead = 0;
                while (bytesRead < prefix.Length)
                {
                    var read = stream.Read(prefix, bytesRead, prefix.Length - bytesRead);
                    if (read == 0)
                        break;

                    bytesRead += read;
                }

                var hasUtf8Bom = bytesRead >= 3 && prefix[0] == 0xef && prefix[1] == 0xbb && prefix[2] == 0xbf;
                var hasUtf16Bom = bytesRead >= 2 &&
                                  (prefix[0] == 0xff && prefix[1] == 0xfe ||
                                   prefix[0] == 0xfe && prefix[1] == 0xff);
                var hasUtf32BigEndianBom = bytesRead >= 4 && prefix[0] == 0 && prefix[1] == 0 &&
                                            prefix[2] == 0xfe && prefix[3] == 0xff;

                if (hasUtf8Bom)
                {
                    stream.Position = 3;
                    return;
                }

                stream.Position = 0;
                if (hasUtf16Bom || hasUtf32BigEndianBom)
                    throw new FormatException(
                        "The current wgbooster.dll parser requires a UTF-8 configuration. UTF-16 and UTF-32 byte-order marks are not supported.");
            }

            // TextReader.ReadLine also splits on bare CR, which the SDK reads as part of the line.
            private static string ReadProfileLine(TextReader reader, StringBuilder buffer, int lineNumber)
            {
                buffer.Clear();
                int ch;
                while ((ch = reader.Read()) != -1)
                {
                    // The Windows text-mode stream used for plain SDK profiles stops here, even in comments.
                    if (ch == '\u001a')
                        throw new FormatException(
                            $"Invalid WireGuard configuration line {lineNumber}: remove Ctrl-Z (U+001A).");

                    if (ch == '\r')
                    {
                        if (reader.Read() != '\n')
                            throw new FormatException(
                                $"Invalid WireGuard configuration line {lineNumber}: standalone carriage return. Use LF or CRLF line endings.");
                        break;
                    }

                    if (ch == '\n')
                        break;

                    buffer.Append((char)ch);
                }

                return ch == -1 && buffer.Length == 0 ? null : buffer.ToString();
            }

            private void Parse(TextReader reader)
            {
                string line;
                string currentSection = null;
                const string prefix = "#@ws:";
                var buffer = new StringBuilder();
                var lineNumber = 0;

                while ((line = ReadProfileLine(reader, buffer, lineNumber + 1)) != null)
                {
                    lineNumber++;
                    line = TrimSdkWhitespace(line);
                    if (line.Length == 0 || line[0] == ';')
                        continue;

                    // The SDK strips one prefix before checking for '#' without trimming again.
                    if (line.StartsWith(prefix, StringComparison.Ordinal))
                        line = line.Substring(prefix.Length);

                    if (line.Length == 0 || line[0] == '#')
                        continue;

                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        currentSection = TrimSdkWhitespace(line.Substring(1, line.Length - 2));
                        if (string.IsNullOrEmpty(currentSection))
                            throw new FormatException($"Invalid WireGuard configuration line {lineNumber}: section name is empty.");

                        // The current SDK resets a section when it is repeated; the final section wins.
                        Sections[currentSection] = new Section();
                    }
                    else
                    {
                        var parts = line.Split(new[] { '=' }, 2);
                        var key = TrimSdkWhitespace(parts[0]);
                        // A missing delimiter can make Base64 padding look like the assignment.
                        // Never quote the resulting key, which may contain the secret itself.
                        if (parts.Length != 2 || key.Any(char.IsWhiteSpace))
                            throw new FormatException(
                                $"Invalid WireGuard configuration line {lineNumber}: expected \"key = value\".");

                        // The SDK's second getline fails on a trailing '=' before duplicate keys or sections resolve.
                        var value = TrimSdkWhitespace(parts[1]);
                        if (value.Length == 0)
                        {
                            var field = Profile.TryGetCanonicalKey(currentSection, key, out var canonicalKey)
                                ? $"\"{canonicalKey}\""
                                : "value";
                            throw new FormatException(
                                $"Invalid WireGuard configuration line {lineNumber}: {field} cannot be empty.");
                        }

                        if (key.Length == 0)
                            throw new FormatException(
                                $"Invalid WireGuard configuration line {lineNumber}: key name is empty.");

                        if (string.IsNullOrEmpty(currentSection))
                            throw new FormatException(
                                $"Invalid WireGuard configuration line {lineNumber}: key \"{EscapeDiagnosticToken(key)}\" appears before any section.");

                        if (!Sections.ContainsKey(currentSection))
                            Sections[currentSection] = new Section();
                        if (!Sections[currentSection].KeyValues.ContainsKey(key))
                            Sections[currentSection].KeyValues[key] = new List<string>();
                        Sections[currentSection].KeyValues[key].Add(value);
                    }
                }
            }

            public IEnumerable<string> GetSectionNames()
            {
                return Sections.Keys;
            }

            public Dictionary<string, string> GetSection(string sectionName)
            {
                return Sections.TryGetValue(sectionName, out var section)
                    ? section.KeyValues.ToDictionary(kv => kv.Key,
                        kv => MultiValueKeys.Contains(sectionName + "\0" + kv.Key)
                            ? string.Join(", ", kv.Value)
                            : kv.Value.Last(),
                        StringComparer.Ordinal)
                    : new Dictionary<string, string>(StringComparer.Ordinal);
            }
        }
    }
}
