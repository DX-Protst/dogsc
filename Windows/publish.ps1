[CmdletBinding()]
param(
    [string]$OutDir = (Join-Path $PSScriptRoot 'publish\win-x64'),
    [switch]$FrameworkDependent,
    [switch]$WithSpeech,
    [string]$ModelPath
)
$ErrorActionPreference = 'Stop'
$target = [IO.Path]::GetFullPath($OutDir)
$project = Join-Path $PSScriptRoot 'DogSC\DogSC.Windows.csproj'
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }
$stage = Join-Path ([IO.Path]::GetTempPath()) ('dogsc-publish-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $stage
try {
    dotnet publish $project -c Release -r win-x64 --self-contained $selfContained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false -p:EnableCompressionInSingleFile=$selfContained -p:CopyOutputSymbolsToPublishDirectory=false -o $stage
    if ($LASTEXITCODE -ne 0) { throw 'DogSC publish failed.' }
    $null = New-Item -ItemType Directory -Path $target -Force
    Copy-Item -LiteralPath (Join-Path $stage 'DogSC.Windows.exe') -Destination $target -Force
} finally {
    # Only files in the unique, flat publish directory from this invocation.
    Get-ChildItem -LiteralPath $stage -File | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
    if (-not (Get-ChildItem -LiteralPath $stage -Force)) { Remove-Item -LiteralPath $stage }
}
foreach ($name in 'README.md','THIRD-PARTY-NOTICES.txt','preview.png') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $target -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\LICENSE') -Destination $target -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\Resources\Fonts\LICENSE.txt') -Destination (Join-Path $target 'FONT-LICENSE.txt') -Force
if ($WithSpeech -or $ModelPath) {
    $name = 'ggml-small-q5_1.bin'
    $expected = 'AE85E4A935D7A567BD102FE55AFC16BB595BDB618E11B2FC7591BC08120411BB'
    $models = Join-Path $target 'models'
    $null = New-Item -ItemType Directory -Path $models -Force
    $file = Join-Path $models $name
    $temp = Join-Path $models ([Guid]::NewGuid().ToString('N') + '.partial')
    if ((Test-Path -LiteralPath $file -PathType Leaf) -and (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -eq $expected) {
        Write-Output 'Speech model is already present and verified.'
    } else {
        try {
            if ($ModelPath) {
                Copy-Item -LiteralPath $ModelPath -Destination $temp
            } else {
                $ProgressPreference = 'SilentlyContinue'
                Invoke-WebRequest -UseBasicParsing -Uri "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/$name" -OutFile $temp
            }
            if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $expected) { throw 'Speech model hash mismatch.' }
            Move-Item -LiteralPath $temp -Destination $file -Force
        } finally {
            if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force }
        }
    }
}
Get-FileHash -LiteralPath (Join-Path $target 'DogSC.Windows.exe') -Algorithm SHA256
