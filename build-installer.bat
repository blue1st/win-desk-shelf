@echo off
chcp 65001 > nul
echo ==============================================
echo  DeskShelf for Windows - Installer Build
echo ==============================================

where dotnet >nul 2>&1
if %ERRORLEVEL% neq 0 (
    echo [ERROR] .NET 8 SDK が見つかりません。
    echo https://dotnet.microsoft.com/download/dotnet/8.0 よりインストールしてください。
    pause
    exit /b 1
)

set "ISCC="
if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if "%ISCC%"=="" if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if "%ISCC%"=="" (
    for /f "delims=" %%i in ('where ISCC.exe 2^>nul') do set "ISCC=%%i"
)

if "%ISCC%"=="" (
    echo [ERROR] Inno Setup 6 ^(ISCC.exe^) が見つかりません。
    echo https://jrsoftware.org/isinfo.php または winget install JRSoftware.InnoSetup でインストールしてください。
    pause
    exit /b 1
)

for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "([xml](Get-Content 'DeskShelf.csproj')).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1"`) do set "APP_VER=%%v"
for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "([xml](Get-Content 'DeskShelf.csproj')).Project.PropertyGroup.AssemblyVersion | Where-Object { $_ } | Select-Object -First 1"`) do set "ASM_VER=%%v"

echo.
echo [1/3] ユニットテストを実行中...
dotnet test Tests\DeskShelf.Tests\DeskShelf.Tests.csproj -c Release
if %ERRORLEVEL% neq 0 (
    echo [ERROR] テストに失敗しました。
    pause
    exit /b 1
)

echo.
echo [2/3] ランタイム同梱版をビルド中 ^(v%APP_VER%^)...
dotnet publish DeskShelf.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ./dist/win-x64-standalone
if %ERRORLEVEL% neq 0 (
    echo [ERROR] ビルドに失敗しました。
    pause
    exit /b 1
)

echo.
echo [3/3] Inno Setup インストーラーを生成中...
"%ISCC%" /DMyAppVersion=%APP_VER% /DMyAppAsmVersion=%ASM_VER% /DSourceDir=..\dist\win-x64-standalone /DOutputDir=..\dist\release /DOutputBaseFilename=DeskShelf_%APP_VER%_win-x64_setup installer\DeskShelf.iss

if %ERRORLEVEL% equ 0 (
    echo.
    echo インストーラーのビルドに成功しました！
    echo 出力先: dist\release\DeskShelf_%APP_VER%_win-x64_setup.exe
) else (
    echo.
    echo [ERROR] インストーラーの生成に失敗しました。
)

pause
