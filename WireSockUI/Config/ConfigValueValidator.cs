using System;
using System.Collections.Generic;
using System.Text;

namespace WireSockUI.Config
{
    internal static class ConfigValueValidator
    {
        public const uint MaximumAmneziaPadding = 1279;

        private static readonly HashSet<string> AmneziaBooleanSpellings = new HashSet<string>(StringComparer.Ordinal)
        {
            "1", "t", "T", "true", "True", "TRUE", "0", "f", "F", "false", "False", "FALSE"
        };

        private static readonly ConfigValueRule[] InterfaceExtensionRuleList =
        {
            new ConfigValueRule("Jc", value => IsUIntDecimalInRange(value, 0, 128), "0...128"),
            new ConfigValueRule("Jd", value => IsUIntDecimalInRange(value, 0, 200), "0...200"),
            new ConfigValueRule("Jmin", value => IsUIntDecimalInRange(value, 0, 1280), "0...1280"),
            new ConfigValueRule("Jmax", value => IsUIntDecimalInRange(value, 0, 1280), "0...1280"),
            new ConfigValueRule("S1", value => IsUIntDecimalInRange(value, 0, MaximumAmneziaPadding),
                $"0...{MaximumAmneziaPadding}"),
            new ConfigValueRule("S2", value => IsUIntDecimalInRange(value, 0, MaximumAmneziaPadding),
                $"0...{MaximumAmneziaPadding}"),
            new ConfigValueRule("S3", value => IsUIntDecimalInRange(value, 0, MaximumAmneziaPadding),
                $"0...{MaximumAmneziaPadding}"),
            new ConfigValueRule("S4", value => IsUIntDecimalInRange(value, 0, MaximumAmneziaPadding),
                $"0...{MaximumAmneziaPadding}"),
            new ConfigValueRule("H1", value => IsUIntOrRange(value, 0, uint.MaxValue),
                $"0...{uint.MaxValue} or an ascending range"),
            new ConfigValueRule("H2", value => IsUIntOrRange(value, 0, uint.MaxValue),
                $"0...{uint.MaxValue} or an ascending range"),
            new ConfigValueRule("H3", value => IsUIntOrRange(value, 0, uint.MaxValue),
                $"0...{uint.MaxValue} or an ascending range"),
            new ConfigValueRule("H4", value => IsUIntOrRange(value, 0, uint.MaxValue),
                $"0...{uint.MaxValue} or an ascending range"),
            new ConfigValueRule("Id", IsProtocolImitationId, "1...253 UTF-8 bytes"),
            new ConfigValueRule("Ip",
                value => IsOneOf(value, "quic", "quic_initial", "dns", "dns_request", "sip", "sip_request",
                    "stun", "stun_request"),
                "one of: quic, quic_initial, dns, dns_request, sip, sip_request, stun, stun_request"),
            new ConfigValueRule("Ib",
                value => IsOneOf(value, "chrome", "chromium", "firefox", "ff", "curl", "random"),
                "one of: chrome, chromium, firefox, ff, curl, random"),
            new ConfigValueRule("HeaderProtectionKey", IsHeaderProtectionKey,
                "32 bytes in hexadecimal or standard Base64", isAmneziaV3: true),
            AmneziaRange("ContentPaddingAddition"),
            AmneziaTimer("RekeyAfterTime"),
            AmneziaTimer("RekeyTimeout"),
            AmneziaTimer("RejectAfterTime"),
            AmneziaTimer("KeepaliveTimeout"),
            AmneziaRange("MaxHandshakeAttempts"),
            new ConfigValueRule("RandomTrailers", IsAmneziaBoolean, "on or off", isAmneziaV3: true),
            new ConfigValueRule("DisableCookies", IsAmneziaBoolean, "on or off", isAmneziaV3: true)
        };

        private static readonly Dictionary<string, ConfigValueRule> InterfaceExtensionRuleLookup =
            BuildInterfaceExtensionRuleLookup();

        public static IEnumerable<ConfigValueRule> InterfaceExtensionRules => InterfaceExtensionRuleList;

        public static bool TryGetInterfaceExtensionRule(string key, out ConfigValueRule rule)
        {
            return InterfaceExtensionRuleLookup.TryGetValue(key ?? string.Empty, out rule);
        }

        private static ConfigValueRule AmneziaRange(string key)
        {
            return new ConfigValueRule(key, IsUInt32ValueOrRange,
                $"0...{uint.MaxValue} or an ordered range", isAmneziaV3: true);
        }

        private static ConfigValueRule AmneziaTimer(string key)
        {
            // The SDK treats (0, 0) as the default, but a running timer must never draw zero.
            return new ConfigValueRule(key, value =>
                    TryParseSdkRange(value, out var low, out var high) && (low > 0 || high == 0),
                $"0 or 0-0 for the default, or 1...{uint.MaxValue} seconds as a value or ordered range",
                isAmneziaV3: true);
        }

        internal static bool IsUInt32ValueOrRange(string value)
        {
            return TryParseSdkRange(value, out _, out _);
        }

        private static bool TryParseSdkRange(string value, out uint low, out uint high)
        {
            low = high = 0;
            return value != null && value.Length <= Profile.MaxNumericValueCharacters &&
                   TryParseUIntRange(value, out low, out high);
        }

        private static bool IsHeaderProtectionKey(string value)
        {
            if (value == null)
                return false;

            if (value.Length == 64)
            {
                foreach (var character in value)
                    if (!Uri.IsHexDigit(character))
                        return false;

                return true;
            }

            if (value.Length == 43)
                value += "=";
            if (value.Length != 44 || value[43] != '=')
                return false;

            try
            {
                // Round-tripping also rejects whitespace and nonzero unused Base64 bits.
                var bytes = Convert.FromBase64String(value);
                return bytes.Length == 32 && Convert.ToBase64String(bytes) == value;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static bool IsAmneziaBoolean(string value)
        {
            return string.Equals(value, "on", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, "off", StringComparison.OrdinalIgnoreCase) ||
                   AmneziaBooleanSpellings.Contains(value);
        }

        public static bool IsUIntDecimalInRange(string value, uint minValue, uint maxValue)
        {
            if (string.IsNullOrWhiteSpace(value))
                return true;

            return TryParseUIntDecimal(value, out var intValue) &&
                   intValue >= minValue &&
                   intValue <= maxValue;
        }

        public static bool IsUIntOrRange(string value, uint minValue, uint maxValue)
        {
            if (string.IsNullOrWhiteSpace(value))
                return true;

            return TryParseUIntRange(value, out var low, out var high) && low >= minValue && high <= maxValue;
        }

        private static bool TryParseUIntRange(string value, out uint low, out uint high)
        {
            low = high = 0;
            var parts = value.Split('-');
            if (parts.Length > 2 || !TryParseUIntDecimal(parts[0], out low))
                return false;

            high = low;
            return parts.Length == 1 || (TryParseUIntDecimal(parts[1], out high) && low <= high);
        }

        public static bool IsBool(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return true;

            var trimmed = value.Trim();
            return string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase);
        }

        // The parser and editor already removed SDK whitespace. Any remaining whitespace is data.
        public static bool IsOneOf(string value, params string[] values)
        {
            if (string.IsNullOrEmpty(value))
                return false;

            foreach (var character in value)
                if (character > 0x7f)
                    return false;

            foreach (var item in values)
                if (string.Equals(value, item, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        public static bool IsProtocolImitationId(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && Encoding.UTF8.GetByteCount(value) <= 253;
        }

        public static bool IsQuicImitationName(string name)
        {
            // The SDK accepts UTF-8 SNI names, including underscores, but rejects ASCII controls.
            if (!IsProtocolImitationId(name))
                return false;

            foreach (var character in name)
                if (character < 0x20 || character == 0x7f)
                    return false;

            return true;
        }

        public static bool IsImitationHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host))
                return false;

            if (Encoding.UTF8.GetByteCount(host) > 253 || host[0] == '.' || host[0] == '-' ||
                host[host.Length - 1] == '.' || host[host.Length - 1] == '-')
                return false;

            var labelLength = 0;
            for (var index = 0; index < host.Length; index++)
            {
                var character = host[index];
                var valid = character >= 'A' && character <= 'Z' ||
                            character >= 'a' && character <= 'z' ||
                            character >= '0' && character <= '9' ||
                            character == '.' || character == '-';
                if (!valid || labelLength == 0 && character == '-')
                    return false;

                if (character == '.')
                {
                    if (labelLength == 0 || labelLength > 63 || host[index - 1] == '-')
                        return false;

                    labelLength = 0;
                    continue;
                }

                labelLength++;
                if (labelLength > 63)
                    return false;
            }

            return labelLength > 0 && labelLength <= 63;
        }

        private static Dictionary<string, ConfigValueRule> BuildInterfaceExtensionRuleLookup()
        {
            var rules = new Dictionary<string, ConfigValueRule>(StringComparer.OrdinalIgnoreCase);

            foreach (var rule in InterfaceExtensionRuleList)
                rules[rule.Key] = rule;

            return rules;
        }

        internal static bool TryParseUIntDecimal(string value, out uint result)
        {
            result = 0;
            if (value == null)
                return false;

            var trimmed = value.Trim(' ', '\t');
            if (trimmed.Length == 0)
                return false;

            foreach (var character in trimmed)
                if (character < '0' || character > '9')
                    return false;

            return uint.TryParse(trimmed, out result);
        }

        internal sealed class ConfigValueRule
        {
            public ConfigValueRule(string key, Func<string, bool> isValid, string expectedValueDescription,
                bool isAmneziaV3 = false)
            {
                Key = key;
                IsValid = isValid;
                ExpectedValueDescription = expectedValueDescription;
                IsAmneziaV3 = isAmneziaV3;
            }

            public string Key { get; }

            public Func<string, bool> IsValid { get; }

            public string ExpectedValueDescription { get; }

            public bool IsAmneziaV3 { get; }
        }
    }
}
