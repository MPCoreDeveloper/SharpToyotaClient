# Starts the SharpToyota dashboard against a real Toyota account for local development.
#
# Credentials are NOT in this file: the app reads them from the folder below while
# ASPNETCORE_ENVIRONMENT=Development (see CredentialStore.ReadDevelopmentFolder). The database
# master password is generated into <DataDir>/master.key on first start and reused afterwards.
#
#   .\scripts\run-dashboard-dev.ps1
#   .\scripts\run-dashboard-dev.ps1 -CredentialsDir D:\secrets -Url http://127.0.0.1:5294
param(
    [string]$CredentialsDir = 'C:\Credentials',
    [string]$DataDir = (Join-Path $env:TEMP 'toyota-dashboard-data'),
    [string]$Url = 'http://127.0.0.1:5090'
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path (Join-Path $CredentialsDir 'ToyotaClientUsername.txt')) -or
    -not (Test-Path (Join-Path $CredentialsDir 'ToyotaClientPassword.txt'))) {
    throw "Expected ToyotaClientUsername.txt and ToyotaClientPassword.txt in '$CredentialsDir'."
}

New-Item -ItemType Directory -Force -Path $DataDir | Out-Null

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:TOYOTA_CREDENTIALS_DIR = $CredentialsDir
$env:DASHBOARD_DATA_DIR = $DataDir

Write-Host "Dashboard : $Url"
Write-Host "Credentials: $CredentialsDir (Development only, never logged)"
Write-Host "Data       : $DataDir"

dotnet run --project (Join-Path $PSScriptRoot '..\src\SharpToyotaClient.Dashboard') `
    --no-launch-profile --urls $Url
