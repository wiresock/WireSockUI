using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using WireSockUI.Config;
using WireSockUI.Forms;
using WireSockUI.Native;

namespace WireSockUI.Tests
{
    internal static partial class Program
    {
        private const string AmneziaV3Options =
            "#@ws:HeaderProtectionKey = 000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f\n" +
            "ContentPaddingAddition = 24-40\nRekeyAfterTime = 110\nRekeyTimeout = 4 - 6\n" +
            "RejectAfterTime = 180\nKeepaliveTimeout = 8-12\nMaxHandshakeAttempts = 3-5\n" +
            "RandomTrailers = oN\n#@ws:DisableCookies = False\n" +
            "S1 = 16\nS2 = 16\nS3 = 16\nS4 = 16\nH1 = 1\nH2 = 2\nH3 = 3\nH4 = 4";

        private static void ProfileValidatesAmneziaV3Options()
        {
            var path = WriteProfileWithInterfaceOptions(AmneziaV3Options);
            try
            {
                new Profile(path);
                foreach (var key in new[] { new string('0', 64), new string('A', 43), new string('A', 43) + "=" })
                {
                    File.WriteAllText(path, ValidConfig().Replace("[Interface]", "[Interface]\nHeaderProtectionKey = " + key));
                    new Profile(path);
                }

                File.WriteAllText(path, ValidConfig().Replace("[Interface]", "[Interface]\nHeaderProtectionKey " + PublicKey));
                try
                {
                    new Profile(path);
                    throw new InvalidOperationException("Accepted a missing key delimiter.");
                }
                catch (FormatException ex)
                {
                    AssertFalse(ex.Message.Contains(PublicKey.TrimEnd('=')), "A diagnostic exposed the header key.");
                }
            }
            finally
            {
                TryDeleteFile(path);
            }

            var rangeKeys = new[]
            {
                "ContentPaddingAddition", "RekeyAfterTime", "RekeyTimeout",
                "RejectAfterTime", "KeepaliveTimeout", "MaxHandshakeAttempts"
            };
            foreach (var key in rangeKeys)
            {
                AssertProfileRejectsInterfaceOption(key + " = 7-6", key);
                AssertProfileRejectsInterfaceOption(key + " = 4294967296", key);
                AssertProfileRejectsInterfaceOption(key + " = ", key);
            }

            AssertProfileRejectsInterfaceOption("HeaderProtectionKey = " + new string('g', 64), "HeaderProtectionKey");
            AssertProfileRejectsInterfaceOption("HeaderProtectionKey = " + new string('A', 42) + "B=", "HeaderProtectionKey");
            AssertProfileRejectsInterfaceOption("HeaderProtectionKey = " + new string('A', 44), "HeaderProtectionKey");
            AssertProfileRejectsInterfaceOption("RandomTrailers = tRuE", "RandomTrailers");
            AssertProfileRejectsInterfaceOption("DisableCookies = yes", "DisableCookies");
            AssertProfileRejectsInterfaceOption("RandomTrailers =\nRandomTrailers = true", "RandomTrailers");
            AssertProfileRejectsInterfaceOption("keepaliveTimeout = 5", "expects \"KeepaliveTimeout\"");
            AssertProfileRejectsPeerOption("RandomTrailers = true", "not supported");
            AssertProfileRejectsInterfaceOption("ScriptExecTimeout = 1-3", "ScriptExecTimeout");
        }

        private const string HeaderPadding =
            "S1 = 12\nS2 = 12\nS3 = 12\nS4 = 12\nH1 = 1\nH2 = 2\nH3 = 3\nH4 = 4";

        private static void AssertHeaderProtectionProfileLoads(string options)
        {
            var path = WriteProfileWithInterfaceOptions(options);
            try
            {
                AssertTrue(new Profile(path).HasAmneziaV3Options,
                    "An explicit header protection key must select AmneziaWG 3.x even when disabled.");
            }
            finally
            {
                TryDeleteFile(path);
            }
        }

        private static void HeaderProtectionRequiresPadding()
        {
            var base64 = new string('A', 42) + "E";
            foreach (var key in new[] { new string('0', 63) + "1", base64, base64 + "=" })
            {
                var option = "#@ws:HeaderProtectionKey = " + key;
                var path = WriteProfileWithInterfaceOptions(option);
                try
                {
                    new Profile(path);
                    throw new InvalidOperationException("Accepted header protection without padding.");
                }
                catch (FormatException ex)
                {
                    AssertTrue(ex.Message.Contains("HeaderProtectionKey") && ex.Message.Contains("12"),
                        "Expected an actionable header protection diagnostic.");
                    foreach (var field in new[] { "S1", "S2", "S3", "S4" })
                        AssertTrue(ex.Message.Contains(field), "Missing padding diagnostic for " + field);
                    AssertFalse(ex.Message.Contains(key.TrimEnd('=')), "The diagnostic exposed the header key.");
                }
                finally
                {
                    TryDeleteFile(path);
                }

                AssertHeaderProtectionProfileLoads(option + "\n" + HeaderPadding);
            }
        }

        private static void HeaderProtectionChecksMinimum()
        {
            var key = "HeaderProtectionKey = " + new string('1', 64) + "\n";
            foreach (var field in new[] { "S1", "S2", "S3", "S4" })
            {
                var line = field + " = 12";
                AssertProfileRejectsInterfaceOption(key + HeaderPadding.Replace(line, field + " = 11"), field);
                AssertProfileRejectsInterfaceOption(key + HeaderPadding.Replace(line, ""), field);
            }

            var legacy = HeaderPadding.Replace("S3 = 12\nS4 = 12\n", "");
            AssertProfileRejectsInterfaceOption(key + legacy, "S3");
            AssertHeaderProtectionProfileLoads(key + "HeaderProtectionKey = " + new string('0', 64) + "\n" + legacy);
        }

        private static void HeaderProtectionChecksSipPadding()
        {
            var key = "HeaderProtectionKey = " + new string('1', 64) + "\n";
            var maximum = HeaderPadding.Replace("12", "30");
            var oversized = maximum.Replace("S4 = 30", "S4 = 31");
            foreach (var protocol in new[] { "sip", "SIP_REQUEST" })
            {
                var sip = "Id = example.com\nIp = " + protocol + "\n";
                AssertProfileRejectsInterfaceOption(sip + key + oversized, "S4");
                AssertProfileRejectsInterfaceOption(sip + key + oversized.Replace("S1 = 30", "S1 = 31"), "S4");
                AssertHeaderProtectionProfileLoads(sip + key + maximum);
                AssertHeaderProtectionProfileLoads(sip + "HeaderProtectionKey = " + new string('A', 43) + "\n" + oversized);
            }

            AssertHeaderProtectionProfileLoads("Id = example.com\nIp = quic\n" + key + oversized);
        }

        private static void StrictDnsValidatesImitationHost()
        {
            foreach (var protocol in new[] { "dns", "DNS_REQUEST" })
            {
                var options = "RandomTrailers = false\n#@ws:Ip = " + protocol + "\nId = ";
                var invalidHosts = new[]
                {
                    "my_host.example.com", "a..b", "example.com.", "-host.example", "host-.example",
                    new string('a', 64) + ".example", "h\u00f6st.example", "example.com\u00a0"
                };
                foreach (var invalid in invalidHosts)
                    AssertProfileRejectsInterfaceOption(options + invalid, "DNS imitation");

                AssertSdkProfileLoads(options + new string('a', 63) + ".xn--p1ai", true);
            }
        }

        private static void StrictQuicValidatesImitationName()
        {
            foreach (var protocol in new[] { "", "Ip = quic\n", "Ip = QUIC_INITIAL\n" })
            {
                var options = protocol + "RekeyTimeout = 0\nId = ";
                foreach (var control in new[] { '\t', '\u001f', '\u007f' })
                    AssertProfileRejectsInterfaceOption(options + "bad" + control + "host", "QUIC imitation");

                AssertSdkProfileLoads(options + "my_host.example.com", true);
                AssertSdkProfileLoads(options + new string('\u00e9', 126) + "a", true);
                AssertProfileRejectsInterfaceOption(options + new string('\u00e9', 127), "Id");
                AssertProfileRejectsInterfaceOption(options + new string('a', 252) + "\u00a0", "Id");
            }
        }

        private static void ImitationValidationRespectsMode()
        {
            const string dns = "Id = my_host.example.com\nIp = dns";
            AssertSdkProfileLoads(dns, false);
            AssertSdkProfileLoads("Ip = quic\nId = bad\thost", false);
            foreach (var protocol in new[] { "stun", "STUN_REQUEST" })
                AssertSdkProfileLoads("Ip = " + protocol + "\nId = bad\thost\nDisableCookies = false", true);

            AssertProfileRejectsInterfaceOption("Ip = stun\u00a0\nId = bad\thost\nDisableCookies = false", "Ip");
            AssertSdkProfileLoads("DisableCookies = false\n" + dns + "\nIp = quic", true);
            AssertProfileRejectsInterfaceOption("Ip = quic\n" + dns + "\nDisableCookies = false", "DNS imitation");
        }

        private static void ImitationCountsStunIdBytes()
        {
            foreach (var strict in new[] { true, false })
            {
                var options = (strict ? "RandomTrailers = false\n" : "") + "Ip = stun\nId = \t";
                AssertSdkProfileLoads(options + new string('a', 251) + "\u00a0 \t", strict);
                AssertProfileRejectsInterfaceOption(options + new string('a', 252) + "\u00a0 \t", "Id");
                AssertProfileRejectsInterfaceOption(options + "\u2003" + new string('a', 251), "Id");
            }
        }

        private static void ImitationChecksTokenWhitespace()
        {
            foreach (var strict in new[] { true, false })
            {
                var options = (strict ? "DisableCookies = false\n" : "") + "Id = example.com\n";
                AssertSdkProfileLoads(options + "Ip = \tQuIc \n#@ws:Ib = \tChRoMe \t", strict);
                AssertProfileRejectsInterfaceOption(options + "Ip = quic\nIb = chrome\u00a0", "Ib");
                AssertProfileRejectsInterfaceOption(options + "#@ws:Ib = \u2003FF", "Ib");
                AssertProfileRejectsInterfaceOption(options + "Ip = \u00a0stun", "Ip");
                AssertProfileRejectsInterfaceOption(options + "Ip = sip\nId = example.com\u00a0", "SIP imitation");
            }
        }

        private static void EditorChecksImitationWhitespace()
        {
            using (var editor = new FrmEdit())
            {
                const string section = "[Interface]\n";
                AssertTrue(EditorHasSyntaxDiagnostics(editor, section + "Ib = chrome\u00a0"),
                    "The editor stripped a nonbreaking space from the browser name.");
                AssertTrue(EditorHasSyntaxDiagnostics(editor, section + "#@ws:Ip = \u2003quic"),
                    "The editor stripped an em space from the protocol name.");
                AssertTrue(EditorHasSyntaxDiagnostics(editor, section + "Id = " + new string('a', 252) + "\u00a0"),
                    "The editor accepted a 254-byte imitation ID.");
                AssertTrue(EditorHasSyntaxDiagnostics(editor, section + "Id = \u00a0"),
                    "The editor accepted a blank imitation ID.");
                AssertFalse(EditorHasSyntaxDiagnostics(editor,
                    section + "Ip = \tQUIC \nIb = FF\t\nId = " + new string('a', 251) + "\u00a0"),
                    "The editor rejected valid SDK spacing or a 253-byte imitation ID.");
            }
        }

        private static void StrictBurstRequiresPositiveMinimum()
        {
            const string strict = "RandomTrailers = false\n";
            const string bounds = "Jmin = 0\nJmax = 100";

            AssertSdkProfileLoads("Jc = 1\n" + bounds, false);
            AssertSdkProfileLoads(strict + "Jc = 0\n" + bounds, true);
            AssertSdkProfileLoads(strict + "Jc = 1", true);
            AssertSdkProfileLoads(strict + "Jc = 1\nJmin = 1\nJmax = 100", true);
            AssertProfileRejectsInterfaceOption(strict + "Jc = 1\n" + bounds, "Jmin");
        }

        private static void StrictBurstValidatesMinimumWithImitation()
        {
            const string options = "Id = example.com\nIp = dns\n#@ws:Jmin = 00\nJmax = 100\nRekeyTimeout = 0";
            AssertSdkProfileLoads(options, true);
            AssertSdkProfileLoads(options + "\nJc = 1\nJc = 0", true);
            AssertSdkProfileLoads(options + "\nJc = 1\nJmin = 1", true);
            AssertProfileRejectsInterfaceOption(options + "\nJc = 0\n#@ws:Jc = 01", "Jmin");
        }

        private static void AssertSdkProfileLoads(string options, bool strict)
        {
            var path = WriteProfileWithInterfaceOptions(options);
            try
            {
                AssertTrue(new Profile(path).HasAmneziaV3Options == strict, "Unexpected AmneziaWG mode.");
            }
            finally
            {
                TryDeleteFile(path);
            }
        }

        private static void ProfileValidatesKeepaliveRanges()
        {
            var path = WriteConfig(ValidConfig());
            try
            {
                foreach (var value in new[] { "0", "0-0", "25-25", "0-30", "25 \t- 35", "70000-4294967295" })
                {
                    File.WriteAllText(path, ValidConfig() + "PersistentKeepalive = " + value + "\n");
                    AssertEqual(value, new Profile(path).PersistentKeepAlive);
                }
            }
            finally
            {
                TryDeleteFile(path);
            }

            var invalid = new[]
            {
                "", "25-", "-25", "+2", "5-4", "1-2-3", "1-4294967296", "2-3s", "2-\u00a03", new string('0', 33)
            };
            foreach (var value in invalid)
                AssertProfileRejectsPeerOption("PersistentKeepalive = " + value, "PersistentKeepalive");
        }

        private static readonly string[] AmneziaTimers =
            { "RekeyAfterTime", "RekeyTimeout", "RejectAfterTime", "KeepaliveTimeout" };

        private static void ProfileValidatesAmneziaTimers()
        {
            foreach (var key in AmneziaTimers)
            {
                AssertProfileRejectsInterfaceOption(key + " = 0-5", key);
                AssertProfileRejectsInterfaceOption("#@ws:" + key + " = 00 \t- 30", key);
            }

            foreach (var value in new[] { "0", "0-0", "1", "1-5", "5-5" })
            {
                var timers = string.Join("\n", AmneziaTimers.Select(key => key + " = " + value));
                var path = WriteProfileWithInterfaceOptions(
                    timers + "\nContentPaddingAddition = 0-8\nMaxHandshakeAttempts = 0-3");
                try
                {
                    File.AppendAllText(path, "PersistentKeepalive = 0-30\n");
                    AssertEqual("0-30", new Profile(path).PersistentKeepAlive);
                }
                finally
                {
                    TryDeleteFile(path);
                }
            }
        }

        private static void EditorValidatesAmneziaTimers()
        {
            using (var editor = new FrmEdit())
            {
                var text = GetRequiredPrivateControl<RichTextBox>(editor, "txtEditor");
                foreach (var key in AmneziaTimers)
                {
                    var assignment = "[Interface]\n#@ws:" + key + " = ";
                    AssertTrue(EditorHasSyntaxDiagnostics(editor, assignment + "0-30"),
                        "The editor accepted a zero-based range for " + key);
                    text.Select(text.Text.IndexOf("0-30", StringComparison.Ordinal), 1);
                    AssertTrue(text.SelectionFont.Underline, "Expected a visible timer warning for " + key);
                    AssertFalse(EditorHasSyntaxDiagnostics(editor, assignment + "0-0"),
                        "The editor rejected the default timer for " + key);
                }

                AssertFalse(EditorHasSyntaxDiagnostics(editor,
                    "[Interface]\nMaxHandshakeAttempts = 0-3\nContentPaddingAddition = 0-8\n[Peer]\nPersistentKeepalive = 0-30"),
                    "Count, padding and peer keepalive ranges may start at zero.");
            }
        }

        private static void ProfileImportChecksLineEndings()
        {
            var valid = ValidConfig().Replace("[Interface]\n", "[Interface]\n# comment\nRandomTrailers = on\n");
            var source = WriteConfig(valid.Replace("# comment\n", "# comment\r"));
            var copy = source + ".tmp";
            try
            {
                ProfileImportService.CopyProfileToTemporaryFile(source, copy);
                AssertTrue(File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(copy)),
                    "The import copy must preserve the original line endings.");
                AssertThrows<FormatException>(() => new Profile(copy), "line 2");

                File.WriteAllText(copy, ValidConfig() + "# comment\r");
                AssertThrows<FormatException>(() => new Profile(copy), "carriage return");

                foreach (var separator in new[] { "\n", "\r\n" })
                {
                    File.WriteAllText(copy, valid.TrimEnd('\n').Replace("\n", separator));
                    AssertTrue(new Profile(copy).HasAmneziaV3Options, "The setting after the comment should apply.");
                }
            }
            finally
            {
                TryDeleteFile(copy);
                TryDeleteFile(source);
            }
        }

        private static void ProfileRejectsTextModeEof()
        {
            AssertProfileRejectsPeerOption("# note\u001a\nPersistentKeepalive = 25-35", "Ctrl-Z");
            AssertProfileRejectsInterfaceOption("; note\u001a\r\nRandomTrailers = false", "line 4");
            AssertProfileRejectsPeerOption("PersistentKeepalive = 25\u001a-35", "Ctrl-Z");
        }

        private static void ProfileChecksHeaderDefaults()
        {
            var strict = "HeaderProtectionKey = " + new string('1', 64) + "\n" + HeaderPadding;
            for (var i = 1; i <= 4; i++)
            {
                var key = "H" + i;
                var assignment = key + " = " + i;
                foreach (var blank in new[] { "", " \t", "\u00a0", "\u2003" })
                    AssertProfileRejectsInterfaceOption(strict.Replace(assignment, key + " = " + blank), key);
                foreach (var value in new[] { "0", "0-0" })
                    AssertHeaderProtectionProfileLoads(strict.Replace(assignment, key + " = " + value));
            }
        }

        private static void ProfileRejectsShadowedEmptyAssignments()
        {
            AssertProfileRejectsInterfaceOption("Id =\nId = example.com\nRandomTrailers = false", "Id");
            AssertProfileRejectsInterfaceOption("#@ws:S1 = \t\n" + HeaderPadding, "S1");
            AssertProfileRejectsInterfaceOption("H1 =\n" + HeaderPadding, "H1");
            AssertProfileRejectsInterfaceOption("Jmin =\nJmin = 1\nJmax = 10\nJc = 1", "Jmin");
            AssertProfileRejectsPeerOption("Endpoint =\nEndpoint = example.com:51820", "Endpoint");

            var path = WriteConfig("[Interface]\n#@ws:Ip = \t\n" + ValidConfig());
            try
            {
                AssertThrows<FormatException>(() => new Profile(path), "Ip");
            }
            finally
            {
                TryDeleteFile(path);
            }
        }

        private static void TemplateOmitsKeyAndProxyExamples()
        {
            using (var editor = new FrmEdit())
            {
                var template = GetRequiredPrivateControl<RichTextBox>(editor, "txtEditor").Text;
                var path = WriteConfig(template.Replace("PublicKey =", "PublicKey = " + PublicKey));
                try
                {
                    var profile = new Profile(path);
                    AssertTrue(profile.PresharedKey == null, "The template supplied an empty preshared key.");
                    AssertTrue(profile.Socks5Proxy == null, "The template enabled the sample SOCKS5 proxy.");
                    AssertTrue(profile.Socks5ProxyUsername == null && profile.Socks5ProxyPassword == null,
                        "The template supplied sample proxy credentials.");
                    AssertTrue(profile.Socks5ProxyAllTraffic == null, "The template set a proxy routing option.");
                }
                finally
                {
                    TryDeleteFile(path);
                }
            }
        }

        private static void ProfileRejectsEmptyPresharedKey()
        {
            AssertProfileRejectsPeerOption("PresharedKey = \t", "PresharedKey");
            AssertProfileRejectsPeerOption("PresharedKey = \u00a0", "PresharedKey");
            AssertProfileRejectsPeerOption("PresharedKey =\nPresharedKey = " + PublicKey, "PresharedKey");
        }

        private static void EditorChecksEmptyValuesAndTextModeEof()
        {
            using (var editor = new FrmEdit())
            {
                var invalid = new[]
                {
                    "[Interface]\n#@ws:H1 = \t", "[Interface]\nH2 = \u00a0", "[Interface]\nS1 =",
                    "[Peer]\nPresharedKey =", "[Peer]\n# note\u001a\nPersistentKeepalive = 25-35"
                };
                foreach (var sample in invalid)
                    AssertTrue(EditorHasSyntaxDiagnostics(editor, sample), "The editor missed " + sample);

                AssertFalse(EditorHasSyntaxDiagnostics(editor,
                    "[Interface]\nH1 = 0\nH2 = 0-0\n[Peer]\n# PresharedKey =\nPersistentKeepalive = 25-35"),
                    "The editor rejected default headers or a commented placeholder.");
            }
        }

        private static void ProfileRejectsNonSdkKeyWhitespace()
        {
            AssertProfileRejectsInterfaceOption("RandomTrailers\u00a0=on", null);
            AssertProfileRejectsInterfaceOption("\u00a0RandomTrailers = on", null);
            AssertProfileRejectsInterfaceOption("\u00a0#@ws:RandomTrailers = on", null);
            AssertProfileRejectsInterfaceOption("#@ws:\u2003RandomTrailers = on", null);
            AssertProfileRejectsPeerOption("PersistentKeepalive\u00a0= 25-35", null);
        }

        private static void ProfileRejectsNonSdkValueWhitespace()
        {
            AssertProfileRejectsPeerOption("PersistentKeepalive = \u00a025-35", "PersistentKeepalive");
            AssertProfileRejectsPeerOption("PersistentKeepalive = 25-35\u00a0", "PersistentKeepalive");
            AssertProfileRejectsInterfaceOption("#@ws:RandomTrailers = on\u2003", "RandomTrailers");
            AssertProfileRejectsInterfaceOption("RekeyTimeout = \u00a04-6", "RekeyTimeout");
        }

        private static void ProfileRejectsShadowedEmptyKeepalive()
        {
            AssertProfileRejectsPeerOption("PersistentKeepalive =\nPersistentKeepalive = 25-35", "PersistentKeepalive");
            AssertProfileRejectsPeerOption("#@ws:PersistentKeepalive = \t\nPersistentKeepalive = 25", "PersistentKeepalive");

            // Nonempty scalar assignments still use the last value, including a later range.
            var path = WriteProfileWithInterfaceOptions("\t#@ws:\tRandomTrailers \t= on\t");
            try
            {
                File.AppendAllText(path, "PersistentKeepalive = 25\n#@ws: PersistentKeepalive\t= 25 - 35\t\n");
                var profile = new Profile(path);
                AssertTrue(profile.HasAmneziaV3Options, "Expected the SDK to recognize space and tab padding.");
                AssertEqual("25 - 35", profile.PersistentKeepAlive);
            }
            finally
            {
                TryDeleteFile(path);
            }
        }

        private static void ProfileRejectsEmptyKeepaliveInEarlierSection()
        {
            var path = WriteConfig(ValidConfig().Replace("[Peer]", "[Peer]\nPersistentKeepalive = \t\n[Peer]") +
                                   "PersistentKeepalive = 25-35\n");
            try
            {
                AssertThrows<FormatException>(() => new Profile(path), "PersistentKeepalive");
            }
            finally
            {
                TryDeleteFile(path);
            }
        }

        private const string PrefixedComments =
            "#@ws:#@ws:RandomTrailers =\n#@ws:#@ws: HeaderProtectionKey\n#@ws:# comment\n#@ws:#@ws:DisableCookies = true";

        private static void ProfileIgnoresPrefixedComments()
        {
            var path = WriteProfileWithInterfaceOptions(PrefixedComments);
            try
            {
                AssertFalse(new Profile(path).HasAmneziaV3Options, "Comments must not require AmneziaWG 3.x support.");
            }
            finally
            {
                TryDeleteFile(path);
            }

            AssertProfileRejectsInterfaceOption("#@ws: # HeaderProtectionKey", null);
        }

        private static void CheckSdkProfileSupport()
        {
            var path = WriteProfileWithInterfaceOptions("#@ws:DisableCookies = false");
            try
            {
                var profile = new Profile(path);
                AssertThrows<NotSupportedException>(
                    () => WireSockNativeApi.ValidateProfileSupport(profile, false, name => false), "AmneziaWG");
                WireSockNativeApi.ValidateProfileSupport(profile, false, name => name == "wgb_create_tunnel_ex2");

                File.AppendAllText(path, "PersistentKeepalive = 25-35\n");
                var combined = new Profile(path);
                AssertThrows<NotSupportedException>(
                    () => WireSockNativeApi.ValidateProfileSupport(combined, true, name => name == "wgbp_create_tunnel_ex2"),
                    "PersistentKeepalive");
                WireSockNativeApi.ValidateProfileSupport(combined, true,
                    name => name == "wgbp_create_tunnel_ex2" || name == "wgbp_create_tunnel_ex3");

                var peerOnly = new Profile { PersistentKeepAlive = "0-30" };
                WireSockNativeApi.ValidateProfileSupport(peerOnly, false, name => name == "wgb_create_tunnel_ex3");
                AssertThrows<NotSupportedException>(
                    () => WireSockNativeApi.ValidateProfileSupport(peerOnly, true, name => name == "wgb_create_tunnel_ex3"),
                    "PersistentKeepalive");
                WireSockNativeApi.ValidateProfileSupport(new Profile { PersistentKeepAlive = "25" }, false,
                    name => throw new InvalidOperationException("Legacy settings should not need new SDK exports."));
            }
            finally
            {
                TryDeleteFile(path);
            }
        }

        private static bool EditorHasSyntaxDiagnostics(FrmEdit editor, string profileText)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            GetRequiredPrivateControl<RichTextBox>(editor, "txtEditor").Text = profileText;
            typeof(FrmEdit).GetMethod("ApplySyntaxHighlighting", flags).Invoke(editor, null);
            return (bool)typeof(FrmEdit).GetField("_hasSyntaxDiagnostics", flags).GetValue(editor);
        }

        private static void EditorValidatesSdkProfileValues()
        {
            using (var editor = new FrmEdit())
            {
                var valid = ValidConfig().Replace("[Interface]", "[Interface]\n" + AmneziaV3Options) +
                            "PersistentKeepalive = 25-35\n";
                AssertFalse(EditorHasSyntaxDiagnostics(editor, valid), "The editor flagged a valid SDK profile.");

                var invalidProfiles = new[]
                {
                    valid.Replace("25-35", "35-25"), valid.Replace("oN", "yes"), valid.Replace("24-40", "24-")
                };
                foreach (var invalid in invalidProfiles)
                    AssertTrue(EditorHasSyntaxDiagnostics(editor, invalid), "The editor missed an invalid SDK value.");
            }
        }

        private static void EditorUnderlinesEmptyAssignments()
        {
            using (var editor = new FrmEdit())
            {
                var text = GetRequiredPrivateControl<RichTextBox>(editor, "txtEditor");
                AssertTrue(EditorHasSyntaxDiagnostics(editor, "[Interface]\nRandomTrailers ="),
                    "The editor missed an empty option.");
                text.Select(text.Text.IndexOf("RandomTrailers", StringComparison.Ordinal), 1);
                AssertTrue(text.SelectionFont.Underline, "The empty option must be visibly underlined.");

                const string duplicate = "[Peer]\nPersistentKeepalive = \t\nPersistentKeepalive = 25-35";
                AssertTrue(EditorHasSyntaxDiagnostics(editor, duplicate), "A later range hid a blank assignment.");
                text.Select(text.Text.IndexOf("PersistentKeepalive", StringComparison.Ordinal), 1);
                AssertTrue(text.SelectionFont.Underline, "The blank keepalive must be visibly underlined.");
                text.Select(text.Text.LastIndexOf("PersistentKeepalive", StringComparison.Ordinal), 1);
                AssertFalse(text.SelectionFont.Underline, "The valid duplicate should remain unmarked.");

                AssertFalse(EditorHasSyntaxDiagnostics(editor, duplicate.Replace("= \t", "= 25")),
                    "Correcting the blank keepalive should clear the warning.");
                text.Select(text.Text.IndexOf("PersistentKeepalive", StringComparison.Ordinal), 1);
                AssertFalse(text.SelectionFont.Underline, "The corrected key is still underlined.");
            }
        }

        private static void EditorRecognizesPrefixedComments()
        {
            using (var editor = new FrmEdit())
            {
                AssertFalse(EditorHasSyntaxDiagnostics(editor, "[Interface]\n" + PrefixedComments),
                    "A hash immediately after the prefix starts a comment.");
                AssertTrue(EditorHasSyntaxDiagnostics(editor, "[Interface]\n#@ws: # HeaderProtectionKey"),
                    "Whitespace after the prefix prevents the hash from starting a comment.");
            }
        }

        private static void EditorFlagsMalformedSdkKeys()
        {
            using (var editor = new FrmEdit())
            {
                var invalidProfiles = new[]
                {
                    "[Peer]\nPersistentKeepalive\u00a0= 25-35",
                    "[Interface]\n\u00a0RandomTrailers = on",
                    "[Interface]\n\u00a0#@ws:RandomTrailers = on",
                    "[Interface]\n#@ws:\u2003RandomTrailers = on",
                    "[Interface]\n#@ws:RandomTrailers on"
                };
                foreach (var invalid in invalidProfiles)
                    AssertTrue(EditorHasSyntaxDiagnostics(editor, invalid), "The editor skipped a malformed SDK assignment.");

                AssertFalse(EditorHasSyntaxDiagnostics(editor,
                    "[Interface]\n\t#@ws:\tRandomTrailers \t= on\t\n\n; comment\u00a0\n#@WS:ignored\n#@ws:\n"),
                    "The editor should clear warnings for valid spacing, comments and a bare extension prefix.");
            }
        }

        private static void EditorChecksSdkValueWhitespace()
        {
            using (var editor = new FrmEdit())
            {
                AssertTrue(EditorHasSyntaxDiagnostics(editor, "[Peer]\nPersistentKeepalive = 25-35\u00a0\n"),
                    "The editor stripped a trailing nonbreaking space from a keepalive range.");
                var text = GetRequiredPrivateControl<RichTextBox>(editor, "txtEditor");
                text.Select(text.Text.IndexOf("25-35", StringComparison.Ordinal), 1);
                AssertTrue(text.SelectionFont.Underline, "The malformed range should be visibly underlined.");

                AssertTrue(EditorHasSyntaxDiagnostics(editor, "[Interface]\n#@ws:RandomTrailers = on\u2003"),
                    "The editor stripped a trailing em space from a boolean.");
                AssertTrue(EditorHasSyntaxDiagnostics(editor, "[Interface]\nRekeyTimeout = \u00a04-6"),
                    "The editor stripped a leading nonbreaking space from a range.");
                AssertFalse(EditorHasSyntaxDiagnostics(editor, "[Peer]\r\nPersistentKeepalive =\t25 - 35 \t\r\n"),
                    "The editor should accept spaces and tabs around range bounds.");
            }
        }

        private static void EditorChecksSdkSectionWhitespace()
        {
            using (var editor = new FrmEdit())
            {
                AssertTrue(EditorHasSyntaxDiagnostics(editor, "[Interface\u00a0]\nRandomTrailers = on"),
                    "The editor accepted a nonbreaking space in the section name.");
                AssertFalse(EditorHasSyntaxDiagnostics(editor, "[\tInterface ]\nRandomTrailers = on"),
                    "The editor should accept SDK whitespace in section names.");
            }
        }
    }
}
