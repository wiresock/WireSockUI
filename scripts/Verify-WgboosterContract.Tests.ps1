#requires -Version 7.0

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$verify = Join-Path $PSScriptRoot 'Verify-WgboosterContract.ps1'
$pinned = Join-Path $PSScriptRoot '..\sdk-contract'
$definition = Get-Content -LiteralPath (Join-Path $pinned 'wgbooster\wgbooster.def') -Raw
$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\', '/')
$fixture = Join-Path $tempRoot "WireSockUI-contract-$([guid]::NewGuid())"
$definitionPath = Join-Path $fixture 'wgbooster\wgbooster.def'

function Assert-RejectedDefinition {
    param([string] $Scenario, [string] $Contents, [string] $ExpectedError)

    Set-Content -LiteralPath $definitionPath -Value $Contents -Encoding utf8NoBOM
    try {
        & $verify -SdkRoot $fixture 6>$null
    }
    catch {
        if ($_.Exception.Message -notmatch $ExpectedError) {
            throw "$Scenario failed unexpectedly. $($_.Exception.Message)"
        }
        Write-Host "PASS $Scenario"
        return
    }
    throw "Verifier accepted $Scenario."
}

$null = New-Item -ItemType Directory -Path $fixture
try {
    $include = New-Item -ItemType Directory -Path (Join-Path $fixture 'include')
    Copy-Item -LiteralPath (Join-Path $pinned 'include\wgbooster.h') -Destination $include.FullName
    $null = New-Item -ItemType Directory -Path (Join-Path $fixture 'wgbooster')

    # Appending a new export must not require changing the published mappings.
    Set-Content -LiteralPath $definitionPath -Value ($definition + "`nwgb_future @41") -Encoding utf8NoBOM
    & $verify -SdkRoot $fixture
    Write-Host 'PASS new export with an unused ordinal'

    Assert-RejectedDefinition 'duplicate feature ordinal' (
        $definition.Replace('wgb_create_tunnel_ex2 @37', 'wgb_create_tunnel_ex2 @38')) 'duplicate ordinal @38'
    Assert-RejectedDefinition 'swapped feature ordinals' (
        $definition.Replace('wgb_create_tunnel_ex2 @37', 'wgb_create_tunnel_ex2 @38').Replace(
            'wgbp_create_tunnel_ex2 @38', 'wgbp_create_tunnel_ex2 @37')) 'expected @(37|38)'
    Assert-RejectedDefinition 'renumbered managed import' (
        $definition.Replace('wgb_get_handle_ex @11', 'wgb_get_handle_ex @41')) 'expected @11\b'
    Assert-RejectedDefinition 'renumbered unimported export' (
        $definition.Replace('wgb_create_tunnel @1', 'wgb_create_tunnel @41')) 'expected @1\b'
    Assert-RejectedDefinition 'new export reusing an ordinal' ($definition + "`nwgb_future @1") 'duplicate ordinal @1\b'
    Assert-RejectedDefinition 'duplicate export name' ($definition + "`nwgb_get_handle_ex @41") 'duplicate export name'
    Assert-RejectedDefinition 'wrong export case' ($definition.Replace('wgb_get_handle_ex', 'WGB_get_handle_ex')) 'missing.*wgb_get_handle_ex'
    Assert-RejectedDefinition 'missing ordinal' ($definition.Replace(' @40', '')) 'invalid.*ordinal'
    Assert-RejectedDefinition 'zero ordinal' ($definition.Replace(' @40', ' @0')) 'invalid.*ordinal'
    Assert-RejectedDefinition 'out-of-range ordinal' ($definition + "`nwgb_future @65536") 'invalid.*ordinal'
}
finally {
    if ((Split-Path -Parent (Resolve-Path -LiteralPath $fixture).Path) -eq $tempRoot) {
        Remove-Item -LiteralPath $fixture -Recurse -Force
    }
}
