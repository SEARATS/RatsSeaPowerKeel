<#
.SYNOPSIS
    Runs Keel's unit tests (tests\SeaPowerKeel.Tests) against the public, hash-pinned references only: no game files, no files
    from a developer's PC. This is what .github\workflows\tests.yml runs; on a PC with the game, `dotnet test tests\SeaPowerKeel.Tests`
    does the same against the game folder.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'refs.ps1')
$public = Get-PublicRefs $root -IncludeNoesis
dotnet test (Join-Path $root 'tests\SeaPowerKeel.Tests\SeaPowerKeel.Tests.csproj') -c Release `
    "-p:ManagedDir=$($public.ManagedDir)" "-p:BepInExCore=$($public.BepInExCore)"
if ($LASTEXITCODE -ne 0) { throw 'Unit tests failed' }
