# Builds the APK straight with the Android SDK tools, without Gradle.
#
# Why: the app has no third-party libraries, so Gradle (and its ~1 GB of
# downloads plus a network connection on every build) is not needed for
# anything. This script works offline as well.
#
# Run:  powershell -ExecutionPolicy Bypass -File build.ps1
#
# No diacritics in this file on purpose: PowerShell 5.1 reads .ps1 as ANSI,
# so accented characters would come out mangled.

$ErrorActionPreference = "Stop"
# The path is derived from where the script sits - the real path contains
# diacritics and PowerShell 5.1 reads .ps1 as ANSI, so hard-coding it would
# fall apart.
$base  = $PSScriptRoot

# The source code and the key live here with the app. The tools (Java +
# Android SDK) sit OUTSIDE the project, in %LOCALAPPDATA%\da-bt-dynamic-lock-build
# \android-tools: 700 MB of downloads that are meant to be deletable, so
# nothing that could be lost may live there. Not next to the project, because
# the project sits in a folder mirrored to the cloud and the tools would be
# uploaded with it. The path is built from LOCALAPPDATA, so it holds for any
# account and needs no diacritics in this file.
$tools = Join-Path $env:LOCALAPPDATA "da-bt-dynamic-lock-build\android-tools"
# Everything the build takes from there, checked up front: a missing piece
# would otherwise end in a Copy-Item error that says nothing about why. The
# message names what is missing and points to the README, which is in the
# repository - a note inside the tools folder would be gone with the folder.
$needed = @("$tools\jdk", "$tools\sdk\build-tools\34.0.0", "$tools\sdk\platforms\android-34\android.jar")
$missing = @($needed | Where-Object { -not (Test-Path $_) })
if ($missing.Count -gt 0) {
    throw ("The Android build tools are missing: " + ($missing -join ", ") +
        ". README.md (Building from source) says what goes where.")
}
if (-not (Get-ChildItem "$tools\jdk" -Directory)) {
    throw "No JDK inside $tools\jdk. README.md (Building from source) says what goes where."
}

# The Android SDK tools (aapt2, d8, apksigner) are native and CANNOT handle
# paths with diacritics - and this one lives in "Muj disk\...(Work - osobni)".
# So the build runs in a temp folder with a plain ASCII name and the finished
# APK is copied back.
$work = Join-Path $env:TEMP "ddl-build"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Path $work -Force | Out-Null
Copy-Item "$base\src" "$work\app" -Recurse -Force

$app   = "$work\app"
$out   = "$work\output"
$jdk   = (Get-ChildItem "$tools\jdk" -Directory | Select-Object -First 1).FullName

# The tools are copied into the temp folder too - neither aapt2 nor javac
# could read android.jar while it sat in a path with diacritics
Write-Host "0/6  preparing the tools"
Copy-Item "$tools\sdk\build-tools\34.0.0" "$work\bt" -Recurse -Force
New-Item -ItemType Directory -Path "$work\plat" -Force | Out-Null
Copy-Item "$tools\sdk\platforms\android-34\android.jar" "$work\plat\android.jar" -Force

$bt    = "$work\bt"
$plat  = "$work\plat\android.jar"

$env:JAVA_HOME = $jdk
$javac    = "$jdk\bin\javac.exe"
$keytool  = "$jdk\bin\keytool.exe"
$aapt2    = "$bt\aapt2.exe"
$d8       = "$bt\d8.bat"
$zipalign = "$bt\zipalign.exe"
$signer   = "$bt\apksigner.bat"

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Path "$out\res","$out\gen","$out\classes" -Force | Out-Null

# The phone app's version - ONE place, here. Change it here and nowhere else;
# the app reads it back out of its own package. It used to be shared with the
# 1.x Windows app; since the Windows app moved to 2.0 the phone app has its
# own numbering.
$version = "1.6"

# Android compares releases by versionCode, not by the name it shows. Left at
# 1 it would call 1.1 the same build as 1.0 and refuse to see it as an update,
# so it is derived from the same constant: 1.0 -> 10000, 1.2.3 -> 10203.
$vparts = @($version -split '\.') + @('0', '0')
$versionCode = [int]$vparts[0] * 10000 + [int]$vparts[1] * 100 + [int]$vparts[2]
Write-Host "version $version  -> versionCode $versionCode"

Write-Host "1/6  compiling resources (aapt2 compile)"
& $aapt2 compile --dir "$app\res" -o "$out\res.zip"
if ($LASTEXITCODE -ne 0) { throw "aapt2 compile failed" }

Write-Host "2/6  linking the package + generating R.java (aapt2 link)"
& $aapt2 link -o "$out\base.apk" `
    --manifest "$app\AndroidManifest.xml" `
    -I $plat `
    --java "$out\gen" `
    --min-sdk-version 26 --target-sdk-version 34 `
    --version-code $versionCode --version-name "$version" `
    "$out\res.zip"
if ($LASTEXITCODE -ne 0) { throw "aapt2 link failed" }

Write-Host "3/6  compiling Java"
$sources = @(Get-ChildItem -Path "$app\java","$out\gen" -Recurse -Filter *.java | ForEach-Object { $_.FullName })
& $javac -source 8 -target 8 -nowarn -bootclasspath $plat -classpath $plat `
    -d "$out\classes" -encoding UTF-8 $sources
if ($LASTEXITCODE -ne 0) { throw "javac failed" }

Write-Host "4/6  converting to dex (d8)"
$classes = @(Get-ChildItem -Path "$out\classes" -Recurse -Filter *.class | ForEach-Object { $_.FullName })
& $d8 --lib $plat --min-api 26 --output "$out" $classes
if ($LASTEXITCODE -ne 0) { throw "d8 failed" }

Write-Host "5/6  putting the dex into the package and aligning"
Copy-Item "$out\base.apk" "$out\with-dex.apk" -Force
Push-Location $out
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open("$out\with-dex.apk", "Update")
[System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, "$out\classes.dex", "classes.dex") | Out-Null
$zip.Dispose()
Pop-Location
& $zipalign -f 4 "$out\with-dex.apk" "$out\aligned.apk"
if ($LASTEXITCODE -ne 0) { throw "zipalign failed" }

Write-Host "6/6  signing"
# The key lives here with the app, NOT among the tools - those may be deleted,
# the key may not. Without it the app on the phone cannot be updated, it would
# have to be uninstalled first.
$keyPermanent = Join-Path $base "signing-key-DO-NOT-DELETE.jks"
# The password is NOT in this script - it sits next to the key in a file that
# is in .gitignore. It used to be hard-coded here and therefore went into the
# repository.
$passwordFile = Join-Path $base "signing-key-password.txt"
if (Test-Path $passwordFile) {
    $password = (Get-Content $passwordFile | Where-Object { $_.Trim() -ne "" } |
                 Select-Object -Last 1).Trim()
} elseif ($env:DDL_KEYSTORE_PASSWORD) {
    $password = $env:DDL_KEYSTORE_PASSWORD
} else {
    throw "No signing key password: expecting the file $passwordFile or the DDL_KEYSTORE_PASSWORD variable"
}

# The password reaches the tools through the environment, never on the command
# line. A command line is readable by every process of this user - Task Manager
# shows it - and command logging keeps it; an environment block has to be read
# out of the process. Both tools take it that way: keytool as "-storepass:env
# NAME", apksigner as "--ks-pass env:NAME". Verified against these binaries.
$passwordWas = $env:DDL_KEYSTORE_PASSWORD
$env:DDL_KEYSTORE_PASSWORD = $password

$key = "$work\key.jks"             # copied into an ASCII path for signing
try {
    if (-not (Test-Path $keyPermanent)) {
        Write-Host "     (creating a new signing key - DO NOT DELETE, updates need it)"
        # keytool writes an informational message to the error output and
        # PowerShell 5.1 takes that as a failure - so stopping on errors is
        # turned off here for a moment and success is verified by the file
        # appearing
        $ErrorActionPreference = "Continue"
        & $keytool -genkeypair -keystore $key -alias ddl -keyalg RSA -keysize 2048 `
            -validity 10000 -storepass:env DDL_KEYSTORE_PASSWORD `
            -keypass:env DDL_KEYSTORE_PASSWORD `
            -dname "CN=Da BT Dynamic Lock, O=David, C=CZ" | Out-Null
        $ErrorActionPreference = "Stop"
        if (-not (Test-Path $key)) { throw "the signing key was not created" }
        New-Item -ItemType Directory -Path (Split-Path $keyPermanent -Parent) -Force | Out-Null
        Copy-Item $key $keyPermanent -Force
    } else {
        # apksigner runs on Java and a path with diacritics gives it trouble -
        # same as the other tools. That is why the key is copied into an ASCII
        # path for signing.
        Copy-Item $keyPermanent $key -Force
    }
    & $signer sign --ks $key --ks-pass env:DDL_KEYSTORE_PASSWORD `
        --key-pass env:DDL_KEYSTORE_PASSWORD `
        --out "$out\DaBTDynamicLock.apk" "$out\aligned.apk"
    if ($LASTEXITCODE -ne 0) { throw "signing failed" }
}
finally {
    # The copy of the signing key must not outlive the build. It used to sit in
    # TEMP until the NEXT build wiped the folder, so after a failed build - or
    # simply after the last one - the key lay there for as long as nobody built
    # again. This runs even when signing throws, which is exactly the case that
    # used to leave it behind.
    if (Test-Path $key) { Remove-Item $key -Force }
    $env:DDL_KEYSTORE_PASSWORD = $passwordWas
}

Copy-Item "$out\DaBTDynamicLock.apk" "$base\DaBTDynamicLock.apk" -Force
$size = [math]::Round((Get-Item "$base\DaBTDynamicLock.apk").Length / 1KB, 0)
Write-Host ""
Write-Host "DONE: phone\DaBTDynamicLock.apk  ($size kB)"
