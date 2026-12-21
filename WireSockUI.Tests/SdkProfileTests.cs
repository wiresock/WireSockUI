using System;
using System.IO;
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

        private static void EditorValidatesSdkProfileValues()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            using (var editor = new FrmEdit())
            {
                var text = (RichTextBox)typeof(FrmEdit).GetField("txtEditor", flags).GetValue(editor);
                var highlight = typeof(FrmEdit).GetMethod("ApplySyntaxHighlighting", flags);
                var diagnostics = typeof(FrmEdit).GetField("_hasSyntaxDiagnostics", flags);
                var valid = ValidConfig().Replace("[Interface]", "[Interface]\n" + AmneziaV3Options) +
                            "PersistentKeepalive = 25-35\n";
                text.Text = valid;
                highlight.Invoke(editor, null);
                AssertFalse((bool)diagnostics.GetValue(editor), "The editor flagged a valid SDK profile.");

                var invalidProfiles = new[]
                {
                    valid.Replace("25-35", "35-25"), valid.Replace("oN", "yes"), valid.Replace("24-40", "24-")
                };
                foreach (var invalid in invalidProfiles)
                {
                    text.Text = invalid;
                    highlight.Invoke(editor, null);
                    AssertTrue((bool)diagnostics.GetValue(editor), "The editor missed an invalid SDK value.");
                }
            }
        }
    }
}
