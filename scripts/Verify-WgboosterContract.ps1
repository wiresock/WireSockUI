param(
    [Parameter(Mandatory = $true)]
    [string]$SdkRoot
)

$ErrorActionPreference = 'Stop'
$sdkRootPath = (Resolve-Path -LiteralPath $SdkRoot).Path
$headerPath = Join-Path $sdkRootPath 'include\wgbooster.h'
$definitionPath = Join-Path $sdkRootPath 'wgbooster\wgbooster.def'
$managedSourcePath = Join-Path $PSScriptRoot '..\WireSockUI\Native\WireguardBoosterExports.cs'

if (-not (Test-Path -LiteralPath $headerPath -PathType Leaf)) {
    throw "WireSock SDK header was not found at '$headerPath'."
}
if (-not (Test-Path -LiteralPath $definitionPath -PathType Leaf)) {
    throw "WireSock SDK export definition was not found at '$definitionPath'."
}
if (-not (Test-Path -LiteralPath $managedSourcePath -PathType Leaf)) {
    throw "WireSock UI managed SDK declarations were not found at '$managedSourcePath'."
}

# Pin the published ABI independently of the SDK snapshot being checked.
$managedExports = @{
    wgb_get_handle_ex              = 11
    wgb_release_handle             = 15
    wgb_set_log_level              = 17
    wgb_create_tunnel_from_file_w  = 7
    wgb_drop_tunnel                = 9
    wgb_start_tunnel               = 20
    wgb_stop_tunnel                = 21
    wgb_get_tunnel_state           = 14
    wgb_get_tunnel_active          = 13
    wgb_set_network_lock_mode      = 19
    wgb_get_network_lock_mode      = 12
    wgbp_get_handle_ex             = 28
    wgbp_release_handle            = 32
    wgbp_set_log_level             = 33
    wgbp_create_tunnel_from_file_w = 24
    wgbp_drop_tunnel               = 26
    wgbp_start_tunnel              = 35
    wgbp_stop_tunnel               = 36
    wgbp_get_tunnel_state          = 31
    wgbp_get_tunnel_active         = 30
    wgbp_set_network_lock_mode     = 34
    wgbp_get_network_lock_mode     = 29
    wg_reset_network_lock          = 4
    wg_is_network_lock_active      = 3
}

# WireSockUI probes these by name to check file parser support. It still creates
# tunnels through the Unicode file APIs and does not import the structured APIs.
$profileFeatureExports = @{
    wgb_create_tunnel_ex2  = 37
    wgbp_create_tunnel_ex2 = 38
    wgb_create_tunnel_ex3  = 39
    wgbp_create_tunnel_ex3 = 40
}
$requiredExports = $managedExports + $profileFeatureExports
$publishedOrdinals = $requiredExports + @{
    wgb_set_log_verbosity        = 18
    wgb_get_handle               = 10
    wgb_create_tunnel_from_file  = 6
    wgb_create_tunnel            = 1
    wgb_create_tunnel_ex         = 5
    wgb_drop_all_tcp_sockets     = 8
    wgbp_get_handle              = 27
    wgbp_create_tunnel_from_file = 23
    wgbp_create_tunnel           = 2
    wgbp_create_tunnel_ex        = 22
    wgbp_drop_all_tcp_sockets    = 25
    wgb_set_global_option        = 16
}

# Check every entry for collisions, including exports added after this release.
$ordinals = [Collections.Generic.Dictionary[string,int]]::new([StringComparer]::Ordinal)
$namesByOrdinal = @{}
foreach ($line in Get-Content -LiteralPath $definitionPath) {
    $entry = ($line -split ';', 2)[0].Trim()
    if (!$entry -or $entry -eq 'EXPORTS') {
        continue
    }
    if ($entry -cnotmatch '^([A-Za-z_][A-Za-z0-9_]*)[ \t]+@([1-9][0-9]{0,4})$' -or [int]$Matches[2] -gt 65535) {
        throw "Invalid export name or ordinal in wgbooster.def: '$entry'."
    }
    $name = $Matches[1]
    $ordinal = [int]$Matches[2]
    if ($ordinals.ContainsKey($name)) {
        throw "Duplicate export name '$name' in wgbooster.def."
    }
    if ($namesByOrdinal.ContainsKey($ordinal)) {
        throw "Duplicate ordinal @$ordinal in wgbooster.def for '$($namesByOrdinal[$ordinal])' and '$name'."
    }
    $ordinals.Add($name, $ordinal)
    $namesByOrdinal[$ordinal] = $name
}

foreach ($name in $publishedOrdinals.Keys) {
    $expected = $publishedOrdinals[$name]
    if (!$ordinals.ContainsKey($name)) {
        throw "wgbooster.def is missing published export '$name' at @$expected."
    }
    if ($ordinals[$name] -ne $expected) {
        throw "wgbooster.def assigns '$name' @$($ordinals[$name]), expected @$expected."
    }
}

$header = Get-Content -LiteralPath $headerPath -Raw
$managedSource = Get-Content -LiteralPath $managedSourcePath -Raw
$missingDeclarations = @($requiredExports.Keys | Where-Object {
    $header -cnotmatch "\b__stdcall\s+$([regex]::Escape($_))\s*\("
})

if ($missingDeclarations.Count -gt 0) {
    throw "wgbooster.h is missing required WireSock UI declarations: $($missingDeclarations -join ', ')"
}

$signatureChecks = [ordered]@{
    'wgb_log_level values' =
        'enum\s+wgb_log_level\s*\{[^}]*error\s*=\s*0[^}]*warning\s*=\s*1[^}]*info\s*=\s*2[^}]*debug\s*=\s*4[^}]*all\s*=\s*255[^}]*\}'
    'wgb_network_lock_mode values' =
        'enum\s+wgb_network_lock_mode\s*\{[^}]*wgb_network_lock_disabled\s*=\s*0[^}]*wgb_network_lock_enabled\s*=\s*1[^}]*\}'
    'wgb_stats layout' =
        'struct\s+wgb_stats\s*\{\s*int64_t\s+\w+\s*;\s*uint64_t\s+\w+\s*;\s*uint64_t\s+\w+\s*;\s*float\s+\w+\s*;\s*int32_t\s+\w+\s*;[^}]*\}'
    'wg_reset_network_lock signature' =
        'BOOL\s+__stdcall\s+wg_reset_network_lock\s*\(\s*\)'
    'wg_is_network_lock_active signature' =
        'BOOL\s+__stdcall\s+wg_is_network_lock_active\s*\(\s*\)'
}

foreach ($prefix in @('wgb', 'wgbp')) {
    $escapedPrefix = [regex]::Escape($prefix)
    $signatureChecks["$prefix get_handle_ex signature"] =
        "HANDLE\s+__stdcall\s+${escapedPrefix}_get_handle_ex\s*\(\s*void\s*\(\s*\*\s*\w+\s*\)\s*\(\s*const\s+char\s*\*\s*\)\s*,\s*wgb_log_level\s+\w+\s*,\s*void\s*\(\s*\*\s*\w+\s*\)\s*\(\s*wg_tunnel_event\s*\)\s*,\s*const\s+bool\s+\w+\s*,\s*const\s+bool\s+\w+\s*\)"
    $signatureChecks["$prefix release_handle signature"] =
        "void\s+__stdcall\s+${escapedPrefix}_release_handle\s*\(\s*HANDLE\s+\w+\s*\)"
    $signatureChecks["$prefix set_log_level signature"] =
        "void\s+__stdcall\s+${escapedPrefix}_set_log_level\s*\(\s*HANDLE\s+\w+\s*,\s*wgb_log_level\s+\w+\s*\)"
    $signatureChecks["$prefix create_tunnel_from_file_w signature"] =
        "BOOL\s+__stdcall\s+${escapedPrefix}_create_tunnel_from_file_w\s*\(\s*HANDLE\s+\w+\s*,\s*const\s+wchar_t\s*\*\s*\w+\s*\)"
    $signatureChecks["$prefix drop_tunnel signature"] =
        "BOOL\s+__stdcall\s+${escapedPrefix}_drop_tunnel\s*\(\s*HANDLE\s+\w+\s*,\s*BOOL\s+\w+\s*\)"
    $signatureChecks["$prefix start_tunnel signature"] =
        "BOOL\s+__stdcall\s+${escapedPrefix}_start_tunnel\s*\(\s*HANDLE\s+\w+\s*\)"
    $signatureChecks["$prefix stop_tunnel signature"] =
        "BOOL\s+__stdcall\s+${escapedPrefix}_stop_tunnel\s*\(\s*HANDLE\s+\w+\s*\)"
    $signatureChecks["$prefix get_tunnel_state signature"] =
        "wgb_stats\s+__stdcall\s+${escapedPrefix}_get_tunnel_state\s*\(\s*HANDLE\s+\w+\s*\)"
    $signatureChecks["$prefix get_tunnel_active signature"] =
        "BOOL\s+__stdcall\s+${escapedPrefix}_get_tunnel_active\s*\(\s*HANDLE\s+\w+\s*\)"
    $signatureChecks["$prefix set_network_lock_mode signature"] =
        "BOOL\s+__stdcall\s+${escapedPrefix}_set_network_lock_mode\s*\(\s*HANDLE\s+\w+\s*,\s*wgb_network_lock_mode\s+\w+\s*\)"
    $signatureChecks["$prefix get_network_lock_mode signature"] =
        "wgb_network_lock_mode\s+__stdcall\s+${escapedPrefix}_get_network_lock_mode\s*\(\s*HANDLE\s+\w+\s*\)"
}

foreach ($check in $signatureChecks.GetEnumerator()) {
    if ($header -notmatch $check.Value) {
        throw "WireSock SDK contract check failed for $($check.Key)."
    }
}

$missingManagedDeclarations = @($managedExports.Keys | Where-Object {
    $managedSource -notmatch "(?s)\[DllImport\(\s*`"wgbooster\.dll`"(?:(?!\)\]).)*CallingConvention\s*=\s*CallingConvention\.StdCall(?:(?!\)\]).)*\)\]\s*(?:\[return:\s*MarshalAs\([^]]+\)\]\s*)?public\s+static\s+extern\s+[^;]+\b$([regex]::Escape($_))\s*\("
})
if ($missingManagedDeclarations.Count -gt 0) {
    throw "WireSock UI managed declarations are missing SDK exports: $($missingManagedDeclarations -join ', ')"
}

$managedChecks = [ordered]@{
    'WgbLogLevel values' =
        'enum\s+WgbLogLevel\s*\{[^}]*Error\s*=\s*0[^}]*Warning\s*=\s*1[^}]*Info\s*=\s*2[^}]*Debug\s*=\s*4[^}]*All\s*=\s*255[^}]*\}'
    'WgbNetworkLockMode values' =
        'enum\s+WgbNetworkLockMode\s*\{[^}]*Disabled\s*=\s*0[^}]*Enabled\s*=\s*1[^}]*\}'
    'WgbStats packed layout' =
        '\[StructLayout\(LayoutKind\.Sequential,\s*Pack\s*=\s*1\)\]\s*public\s+struct\s+WgbStats\s*\{\s*public\s+long\s+\w+\s*;\s*public\s+ulong\s+\w+\s*;\s*public\s+ulong\s+\w+\s*;\s*public\s+float\s+\w+\s*;\s*public\s+int\s+\w+\s*;[^}]*\}'
}
foreach ($check in $managedChecks.GetEnumerator()) {
    if ($managedSource -notmatch $check.Value) {
        throw "WireSock UI managed contract check failed for $($check.Key)."
    }
}

Write-Host "WireSock SDK contracts match WireSock UI ($($publishedOrdinals.Count) published ordinals, $($managedExports.Count) managed imports and $($profileFeatureExports.Count) profile feature exports checked)."
