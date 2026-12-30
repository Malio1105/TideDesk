param([switch]$Test,[switch]$Package)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs=@("$fx\WPF\PresentationCore.dll","$fx\WPF\PresentationFramework.dll","$fx\WPF\WindowsBase.dll","$fx\System.Xaml.dll","$fx\Microsoft.CSharp.dll","$fx\Microsoft.VisualBasic.dll")
function Build-Tide([string]$Name,[string[]]$InputFiles,[string[]]$Extra){
  & "$fx\csc.exe" /nologo /platform:x64 /optimize+ /codepage:65001 "/out:build\$Name.exe" "/reference:$($refs -join ',')" @Extra @InputFiles
  if ($LASTEXITCODE -ne 0){throw "Failed to compile $Name"}
}
New-Item -ItemType Directory -Path 'build\art' -Force | Out-Null
foreach($n in 'hero','Library','Studio','Dusk'){Copy-Item -LiteralPath "art\$n.png" -Destination 'build\art'}
Build-Tide 'MakeIcon' @('src\Icon.cs') @()
Push-Location -LiteralPath build
try{& .\MakeIcon.exe;if($LASTEXITCODE -ne 0){throw 'Icon generation failed'}}finally{Pop-Location}
Build-Tide 'TideDesk' @('src\Tide.cs','src\Catalog.cs','src\Rooms.cs','src\Storage.cs','src\Maintenance.cs','src\Disk.cs','src\Space.cs') @('/target:winexe','/win32icon:build\Tide.ico')
if($Test){
 Build-Tide 'StorageTests' @('src\Storage.cs','src\Disk.cs','tests\StorageTests.cs') @()
 & .\build\StorageTests.exe
 if($LASTEXITCODE -ne 0){throw 'Storage tests failed'}
 $process=Start-Process -FilePath "$PSScriptRoot\build\TideDesk.exe" -ArgumentList '--check' -WindowStyle Hidden -Wait -PassThru
 if($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath 'build\check\interface.ok')){throw 'UI check failed'}
 Write-Output 'UI tests passed'
}
if($Package){
 $folder='build\TideDesk-windows-x64'
 if(Test-Path -LiteralPath $folder){throw 'Package destination already exists. Rename the old staging folder first.'}
 New-Item -ItemType Directory -Path "$folder\art" | Out-Null
 foreach($n in 'hero','Library','Studio','Dusk'){Copy-Item -LiteralPath "art\$n.png" -Destination "$folder\art"}
 foreach($file in 'build\TideDesk.exe','README.md','LICENSE','ART-LICENSE.md'){Copy-Item -LiteralPath $file -Destination $folder}
 Compress-Archive -LiteralPath $folder -DestinationPath "$folder.zip"
 Get-FileHash -Algorithm SHA256 -LiteralPath "$folder.zip"
}
