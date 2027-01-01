#Requires -Version 7
# Sign files with Azure Artifact Signing. Setup steps: docs/Signing.md.
# The certificate and its key stay in Azure. This script uses the current
# Azure CLI sign-in and never reads or stores a password or key.
param([Parameter(Mandatory)][string[]]$Path)
$ErrorActionPreference = 'Stop'

foreach ($name in 'SIGNING_ENDPOINT','SIGNING_ACCOUNT','SIGNING_PROFILE') {
    if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
        throw "Set $name before signing. See docs/Signing.md."
    }
}
$files = @($Path | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
if ($files -match ',') { throw 'The signing module cannot sign a path that contains a comma.' }

# The same module and version as Microsoft's azure/artifact-signing-action v2.0.0.
$version = '0.1.22'
if (!(Get-Module -ListAvailable -FullyQualifiedName @{ ModuleName='ArtifactSigning'; RequiredVersion=$version })) {
    Install-Module -Name ArtifactSigning -RequiredVersion $version -Repository PSGallery -Scope CurrentUser -Force
}
Import-Module -Name ArtifactSigning -RequiredVersion $version

$options = @{
    Endpoint = $env:SIGNING_ENDPOINT
    CodeSigningAccountName = $env:SIGNING_ACCOUNT
    CertificateProfileName = $env:SIGNING_PROFILE
    Files = $files -join ','
    FileDigest = 'SHA256'
    # Each certificate lasts three days. The timestamp keeps the signature valid after that.
    TimestampRfc3161 = 'http://timestamp.acs.microsoft.com'
    TimestampDigest = 'SHA256'
    Description = 'Whisper Windows'
    DescriptionUrl = 'https://github.com/ramamoo3/Whisper-Windows'
}
# Use only the Azure CLI sign-in.
foreach ($other in 'Environment','WorkloadIdentity','ManagedIdentity','SharedTokenCache','VisualStudio',
    'VisualStudioCode','AzurePowerShell','AzureDeveloperCli','InteractiveBrowser') {
    $options["Exclude${other}Credential"] = $true
}
Invoke-ArtifactSigning @options

foreach ($file in $files) {
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if ($signature.Status -ne 'Valid') { throw "Windows does not trust the signature on ${file}: $($signature.StatusMessage)" }
    if ($null -eq $signature.TimeStamperCertificate) { throw "The signature on $file has no timestamp and would expire in days." }
    Write-Host "Signed $(Split-Path $file -Leaf) as $($signature.SignerCertificate.Subject)"
}
