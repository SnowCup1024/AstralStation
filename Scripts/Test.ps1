[CmdletBinding()]
param(
    [ValidateSet('All', 'Version', 'Steam', 'Storage', 'History', 'Scheduler')]
    [string]$Suite = 'All'
)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $options = @()
    if ($Suite -ne 'All') { $options = @('--filter', "FullyQualifiedName~.$($Suite)Tests.") }
    dotnet test Tests/AstralStation.Tests.csproj @options -- RunConfiguration.TreatNoTestsAsError=true
    if ($LASTEXITCODE) { throw "测试失败 ($Suite)" }
}
finally { Pop-Location }
