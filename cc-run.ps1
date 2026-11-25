param(
  [Parameter(Mandatory=$true, Position=0)]
  [string]$Command
)

$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
Push-Location $project
try {
    & context-compress wrap --mode balanced $Command
}
finally {
    Pop-Location
}
