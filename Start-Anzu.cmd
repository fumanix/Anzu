@echo off
setlocal
if exist "%~dp0src\Redbrim.App\bin\tools\sdk\dotnet.exe" (
    set "DOTNET_ROOT=%~dp0src\Redbrim.App\bin\tools\sdk"
) else if not defined DOTNET_ROOT (
    if exist "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" (
        set "DOTNET_ROOT=%LOCALAPPDATA%\Microsoft\dotnet"
    )
)
if exist "%DOTNET_ROOT%\shared\Microsoft.WindowsDesktop.App\10.*" (
    set "DOTNET_ROOT_X64=%DOTNET_ROOT%"
)
start "" /D "%~dp0src\Redbrim.App\bin\Release" "%~dp0src\Redbrim.App\bin\Release\Anzu.exe" %*
endlocal
