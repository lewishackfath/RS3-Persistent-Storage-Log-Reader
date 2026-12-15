@echo off
setlocal
set "POWERSHELL_TELEMETRY_OPTOUT=1"
set "RS3_READER_DIR=%~dp0"
echo RS3 Persistent Storage Log Reader
echo Please quit RuneScape and the launcher before collecting your report.
echo Nothing is uploaded. Review the report before sharing it.
echo.
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; try { $dir=$env:RS3_READER_DIR; Add-Type -TypeDefinition ([IO.File]::ReadAllText([IO.Path]::Combine($dir,'Reader.cs'))); $report=[RS3Reader]::Run($dir); Write-Host ('Saved to ' + $report); Start-Process -FilePath ([IO.Path]::Combine($env:SystemRoot,'explorer.exe')) -ArgumentList ([char]34 + $report + [char]34) } catch { Write-Host 'Could not open or create the reports. Check the extracted files and folder permissions.'; Write-Host $_.Exception.Message; exit 1 }"
set "result=%errorlevel%"
echo.
pause
exit /b %result%
