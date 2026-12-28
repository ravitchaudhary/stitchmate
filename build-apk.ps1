<#
Builds release APKs for the three mobile apps on this PC.

  .\build-apk.ps1                                    # all three, talking to the live server (https://stitchmate-api.premiumasp.net)
  .\build-apk.ps1 -Server 192.168.1.20:5033          # a local test server instead (plain http, same Wi-Fi)
  .\build-apk.ps1 -Apps DeliveryApp                  # just one app

Needs JDK 17 in C:\Android\jdk and the Android SDK in C:\Android\sdk.
The apps are copied to C:\Android\b before building: native builds fail on long Windows paths,
and this keeps generated android folders and the running Expo servers apart.
APKs are written to C:\Android\apk.
#>
param(
  [string]$Server,
  [string[]]$Apps = @('CustomerApp', 'TailorAssistentApp', 'DeliveryApp')
)

$jdk = Get-ChildItem C:\Android\jdk -Directory -Filter 'jdk-17*' -ErrorAction SilentlyContinue | Select-Object -Last 1
if (-not $jdk) { throw 'JDK 17 was not found in C:\Android\jdk.' }
if (-not (Test-Path C:\Android\sdk\platforms)) { throw 'The Android SDK was not found in C:\Android\sdk.' }

if (-not $Server) { $Server = 'https://stitchmate-api.premiumasp.net' }
if ($Server -notmatch '^https?://') { $Server = "http://$Server" }

$env:JAVA_HOME = $jdk.FullName
$env:ANDROID_HOME = 'C:\Android\sdk'
$env:NODE_ENV = 'production'
$env:CI = '1'
$env:EXPO_PUBLIC_API_URL = "$($Server.TrimEnd('/'))/api/v1"
Write-Host "Built-in server: $env:EXPO_PUBLIC_API_URL"

$short = @{ CustomerApp = 'c'; TailorAssistentApp = 't'; DeliveryApp = 'd' }
$name = @{ CustomerApp = 'StitchMate-Customer'; TailorAssistentApp = 'StitchMate-Tailor'; DeliveryApp = 'StitchMate-Delivery' }
New-Item -ItemType Directory -Force C:\Android\apk, C:\Android\b | Out-Null

foreach ($app in $Apps) {
  if (-not $short.ContainsKey($app)) { throw "Unknown app '$app'." }
  $source = Join-Path $PSScriptRoot $app
  $work = "C:\Android\b\$($short[$app])"
  Write-Host "`n=== $app ===" -ForegroundColor Cyan

  # A previous run can leave locked files behind; clear the old dependencies first (robocopy handles very deep paths).
  if (Test-Path "$work\node_modules") { $e = Join-Path $env:TEMP 'empty-robo'; New-Item -ItemType Directory -Force $e | Out-Null; robocopy $e "$work\node_modules" /MIR /NFL /NDL /NJH /NJS /NP | Out-Null; Remove-Item "$work\node_modules" -Recurse -Force -ErrorAction SilentlyContinue }
  robocopy $source $work /MIR /XD node_modules android ios .expo /NFL /NDL /NJH /NJS /NP | Out-Null
  if ($LASTEXITCODE -ge 8) { throw "Copying $app failed." }

  Push-Location $work
  try {
    npm ci --include=dev --no-audit --no-fund
    if ($LASTEXITCODE) { throw "npm ci failed for $app." }
    npx expo prebuild --platform android --clean --no-install
    if ($LASTEXITCODE) { throw "Generating the Android project failed for $app." }
    Set-Location android
    # Windows path limit: build native code in a short folder and let CMake hash long object names.
    $staging = "C:/Android/x/$($short[$app])"
    if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
    Add-Content app\build.gradle -Encoding ascii -Value @"

android {
    defaultConfig { externalNativeBuild { cmake { arguments "-DCMAKE_OBJECT_PATH_MAX=200" } } }
    externalNativeBuild { cmake { buildStagingDirectory new File("$staging") } }
}
"@
    # Real phones are ARM; leaving out the emulator (x86) builds halves the time and size.
    .\gradlew.bat assembleRelease --console=plain `
      '-PreactNativeArchitectures=arm64-v8a,armeabi-v7a' `
      '-Dorg.gradle.jvmargs=-Xmx4g -XX:MaxMetaspaceSize=1g'
    if ($LASTEXITCODE) { throw "Gradle build failed for $app." }
    $version = (Get-Content ..\app.json -Raw | ConvertFrom-Json).expo.version
    $target = "C:\Android\apk\$($name[$app])-$version.apk"
    Copy-Item app\build\outputs\apk\release\app-release.apk $target -Force
    Write-Host "Created $target" -ForegroundColor Green
  }
  finally { Pop-Location }
}

Get-ChildItem C:\Android\apk -Filter *.apk | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }, LastWriteTime
