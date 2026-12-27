param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]] $Rest
)

$ErrorActionPreference = "Stop"
& python (Join-Path $PSScriptRoot "build-manual.py") @Rest
exit $LASTEXITCODE
