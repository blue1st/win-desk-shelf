@echo off
chcp 65001 > nul
echo ==============================================
echo  DeskShelf for Windows - Test & Release Build
echo ==============================================

where dotnet >nul 2>&1
if %ERRORLEVEL% neq 0 (
    echo [ERROR] .NET 8 SDK が見つかりません。
    echo https://dotnet.microsoft.com/download/dotnet/8.0 よりインストールしてください。
    pause
    exit /b 1
)

echo.
echo [1/3] ユニットテストを実行中...
dotnet test Tests\DeskShelf.Tests\DeskShelf.Tests.csproj -c Release
if %ERRORLEVEL% neq 0 (
    echo [ERROR] テストに失敗しました。
    pause
    exit /b 1
)

echo.
echo [2/3] 単一実行ファイルをビルド中...
dotnet publish DeskShelf.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ./dist

if %ERRORLEVEL% equ 0 (
    echo.
    echo [3/3] ビルド成功！
    echo 出力先: dist\DeskShelf.exe
    echo.
    echo dist\DeskShelf.exe を起動すると、タスクバーのトレイに常駐し、
    echo デスクトップ上にシェルフが表示されます。
) else (
    echo.
    echo [ERROR] ビルドに失敗しました。
)

pause
