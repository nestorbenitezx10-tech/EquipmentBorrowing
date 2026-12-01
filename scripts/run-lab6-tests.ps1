# Lab 6 PostgreSQL integration and verification runner
$ErrorActionPreference = 'Stop'

$connection = $env:LAB6_TEST_CONNECTION_STRING
if ([string]::IsNullOrWhiteSpace($connection)) {
    throw 'Set LAB6_TEST_CONNECTION_STRING to a local PostgreSQL connection for the dedicated campus_equipment_lab6_test database.'
}

if ($connection -notmatch '(?i)(?:^|;)\s*(?:Database|Initial Catalog)\s*=\s*campus_equipment_lab6_test\s*(?:;|$)') {
    throw 'Safety check stopped: the connection string must target the dedicated campus_equipment_lab6_test database.'
}

if ($connection -notmatch '(?i)(?:^|;)\s*(?:Host|Server)\s*=\s*(?:localhost|127\.0\.0\.1|::1)\s*(?:;|$)') {
    throw 'Safety check stopped: the connection string must use localhost or a loopback address.'
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$testProject = Join-Path $repoRoot 'EquipmentBorrowing\tests\EquipmentBorrowing.Tests\EquipmentBorrowing.Tests.csproj'
Push-Location $repoRoot
try {
    dotnet test $testProject --verbosity minimal -m:1
    if ($LASTEXITCODE -ne 0) {
        throw "Lab 6 tests failed with exit code $LASTEXITCODE."
    }
}
finally {
    Pop-Location
}
