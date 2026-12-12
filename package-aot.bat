@echo off
setlocal

rem Publish and verify a win-x64 NativeAOT single executable.
rem The single-exe folder is separate from previous multi-file outputs.

set "REPO_ROOT=%~dp0"
set "PROJECT=%REPO_ROOT%src\ApixPress.App\ApixPress.App.csproj"
set "APIXPRESS_AOT_OUTPUT=%REPO_ROOT%dist\apixpress-aot-single"
set "APIXPRESS_AOT_ZIP=%REPO_ROOT%dist\ApixPress-aot-win-x64.zip"

echo [1/2] Publishing ApixPress with NativeAOT (win-x64)...
dotnet publish "%PROJECT%" -c Release -r win-x64 --self-contained true -o "%APIXPRESS_AOT_OUTPUT%" -p:PublishAot=true -p:PublishTrimmed=true -p:PublishSingleFile=false
if errorlevel 1 exit /b 1

echo [2/2] Verifying the single executable and creating the update zip...
powershell -NoProfile -Command "$ErrorActionPreference = 'Stop'; $exe = Join-Path $env:APIXPRESS_AOT_OUTPUT 'ApixPress.exe'; $files = @(Get-ChildItem -LiteralPath $env:APIXPRESS_AOT_OUTPUT -Recurse -File -Force); if ($files.Count -ne 1 -or $files[0].FullName -ne $exe) { throw 'The NativeAOT output must contain only ApixPress.exe.' }; Compress-Archive -LiteralPath $exe -DestinationPath $env:APIXPRESS_AOT_ZIP -Force"
if errorlevel 1 exit /b 1

echo Run: %APIXPRESS_AOT_OUTPUT%\ApixPress.exe
echo Zip: %APIXPRESS_AOT_ZIP%
endlocal
