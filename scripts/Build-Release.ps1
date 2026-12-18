param([switch]$NoRestore)

$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $options = @()
    if ($NoRestore) { $options += '--no-restore' }
    $project = 'UEAndroidSDKMannager.csproj'
    $version = ([xml](Get-Content -Raw $project)).Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Expected a stable x.y.z version, found $version" }
    dotnet publish $project -c Release -r win-x64 --self-contained true -o dist @options
    if ($LASTEXITCODE) { throw 'Application build failed' }
    $exe = Get-Item dist/UEAndroidSDKMannager.exe
    if ($exe.VersionInfo.FileVersion -ne "$version.0") { throw 'EXE version mismatch' }
    $test = Start-Process -FilePath $exe.FullName -ArgumentList '--self-test' -WindowStyle Hidden -PassThru -Wait
    if ($test.ExitCode) { Get-Content test-result.txt; throw 'Self-test failed' }
    dotnet build installer/Setup.wixproj -c Release @options
    if ($LASTEXITCODE) { throw 'MSI build failed' }
    $msi = Get-Item dist/UEAndroidSDKMannager-Setup-x64.msi

    function Get-ReleaseDigest([System.IO.FileInfo]$Asset) {
        [ordered]@{ size = $Asset.Length; sha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $Asset.FullName).Hash.ToLowerInvariant() }
    }
    $manifest = [ordered]@{
        version = $version
        exe = Get-ReleaseDigest $exe
        msi = Get-ReleaseDigest $msi
    }
    $manifest | ConvertTo-Json | Set-Content -Encoding Ascii dist/update.json
    @("$($manifest.exe.sha256)  $($exe.Name)", "$($manifest.msi.sha256)  $($msi.Name)") |
        Set-Content -Encoding Ascii dist/SHA256SUMS.txt
    Get-Content dist/update.json
}
finally {
    Pop-Location
}
