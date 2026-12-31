<p align="center">
  <img src="Assets/AppIcon.png" width="128" height="128" alt="DeskShelf App Icon">
</p>

<h1 align="center">DeskShelf for Windows</h1>

<p align="center">
  <b>Windows デスクトップ上のファイル・フォルダ・アプリをスッキリ整理するネイティブ常駐シェルフアプリ</b>
</p>

<p align="center">
  <a href="https://github.com/blue1st/win-desk-shelf/releases"><img src="https://img.shields.io/github/v/release/blue1st/win-desk-shelf?style=flat-square&color=6366f1" alt="Release"></a>
  <a href="https://github.com/blue1st/win-desk-shelf/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/blue1st/win-desk-shelf/ci.yml?branch=main&style=flat-square&label=CI" alt="CI"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg?style=flat-square" alt="License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%2F11-lightgrey.svg?style=flat-square" alt="Platform">
  <img src="https://img.shields.io/badge/.NET-8.0%20WPF-purple.svg?style=flat-square" alt="DotNet">
</p>

---

## 📖 概要 (Overview)

**DeskShelf for Windows** は、macOS 版の [DeskShelf (`mac-desk-shelf`)](https://github.com/blue1st/mac-desk-shelf) と同一のコンセプト・機能セットを Windows 10/11 向けにネイティブ実装（.NET 8 WPF + Win32 API）したデスクトップ常駐シェルフアプリです。

タスクバーや Alt+Tab には表示されずシステムトレイに常駐し、シェルフはデスクトップ直上（通常ウィンドウの最背面）にピン留めされるため、普段の作業ウィンドウの邪魔になりません。

---

## ✨ 主な機能 (Features)

- 🗂️ **デスクトップ最背面ピン留め (`HWND_BOTTOM` + `WM_WINDOWPOSCHANGING`)**
  - クリックや操作を行っても常に通常ウィンドウの背面に留まり、タスクバー・Alt+Tab にも表示されません。
- 📦 **デスクトップ項目の自動退避 & 復元（Vault 機能）**
  - デスクトップ直下のファイルやフォルダをシェルフへドラッグ＆ドロップすると、専用の隠しフォルダ（`%USERPROFILE%\.DeskShelfVault`）へ安全に退避し、デスクトップ上からアイコンをスッキリ片付けます。
  - **全ユーザー共通デスクトップ（`C:\Users\Public\Desktop`）にも対応**：シェルフへの D&D 時にオンデマンドの管理者確認（UAC）で一括退避できるほか、トレイメニューの **「共通デスクトップを整理」** から 1 回の UAC で個人デスクトップへ一括移行（以後は UAC 不要で自由に整理可能）または指定シェルフへ直接取り込めます。
  - シェルフから外す／シェルフを削除する／トレイメニューから一括復元すると、個人デスクトップへ自動で戻ります（同名項目がある場合は `(2)` の連番リネームで上書きを防止）。
  - デスクトップ以外の場所（`Downloads` やアプリなど）の項目は元の場所のままショートカット参照として登録されます。
- 🖥️ **マルチディスプレイ構成ごとの配置記憶 & 自動復元**
  - ディスプレイの組み合わせ（EDID / ハードウェア識別子ベース）ごとに各シェルフの位置・サイズを自動で記憶します。
  - サブディスプレイを外したときは、その画面にあったシェルフをメイン画面内へ重なりを避けて自動で一時退避し（1画面時の配置を動かした場合は別レイアウトとして記憶）、再接続すると元のディスプレイ・元の位置へ自動で戻ります。
  - スリープ復帰やディスプレイ構成変更にも対応し、トレイメニューの「ディスプレイ配置」から手動復元・手動記憶・自動復元の ON/OFF や「メイン画面に移動」も操作できます。
- 🧲 **直感的なレイアウト操作**
  - ヘッダーをドラッグして移動（対象ディスプレイの作業領域端に 12px でマグネット吸着）。
  - 右辺・下辺・左下隅・右下隅からドラッグで自由にリサイズ。
  - ヘッダーのダブルクリックまたは折りたたみボタンでタイトルバーのみに収納。
  - 個別・一括での「位置・サイズロック」および「全シェルフ一時非表示」に対応。
- 🎨 **豊富なデザインカスタマイズ（アクリルすりガラス効果）**
  - Windows 10/11 の DWM アクリルブラー背景に対応。
  - 6 種類のテーマカラー（ダークグレー / ミッドナイト / オーシャンブルー / フォレストグリーン / ワインレッド / フロストホワイト）。
  - シェルフ右上の設定（⚙）ポップオーバーからタイトル・テーマカラー・背景の不透明度（15%〜95%）・アイコンサイズ（32px〜72px）・位置ロックをライブ調整可能。
- ⚡ **自動起動 & 便利な操作性**
  - システムトレイからワンクリックで「Windows 起動時に自動起動（常駐）」を ON/OFF。
  - アイコンのダブルクリックで起動（移動・削除済みの項目は警告バッジ表示＆登録解除プロンプト）。
  - アイテム右クリックから「開く」「エクスプローラーで表示」「パスをコピー」「名前を変更...」「シェルフから外す（デスクトップに戻す）／登録解除」を実行可能。
- 🔔 **アップデート自動確認 & 通知**
  - 1 日 1 回（24 時間ごと）自動で GitHub Releases の最新バージョンを確認（ETag キャッシュ・レート制限時フォールバック対応）。
  - 新しいリリースがあればバルーン通知とトレイアイコンのバッジでお知らせし、更新内容の確認・スキップ・Release ページのオープンが可能です。

---

## 🚀 ダウンロード・インストール (Installation)

[GitHub Releases](https://github.com/blue1st/win-desk-shelf/releases) からインストーラー（推奨）またはポータブル ZIP をダウンロードしてください。

| パッケージ | 説明 |
| :--- | :--- |
| `DeskShelf_<version>_win-x64_setup.exe` | **インストーラー版（推奨・ランタイム同梱）**。ウィザード形式でインストールでき、スタートメニュー登録・自動起動設定・Windows「アプリ」からのアンインストールに対応 |
| `DeskShelf_<version>_win-x64_standalone.zip` | ポータブル・ランタイム同梱版（インストーラー不要・.NET 未導入でも起動可能） |
| `DeskShelf_<version>_win-x64.zip` | ポータブル・軽量版（.NET 8.0 Desktop Runtime がインストール済みの Windows 向け） |

---

## 💻 動作環境

- **OS**: Windows 10 (バージョン 1809 以降) / Windows 11 (x64)
- **ランタイム**: `.NET 8.0 Desktop Runtime`（ランタイム同梱版を使用する場合は不要）

---

## 💾 データの保存場所とアンインストール (Data & Uninstall)

| 用途 | パス |
| :--- | :--- |
| シェルフ設定・配置データ | `%APPDATA%\DeskShelf\shelves.json` |
| アプリ動作設定（自動復元・更新確認） | `%APPDATA%\DeskShelf\settings.json` |
| デスクトップ項目の退避フォルダ | `%USERPROFILE%\.DeskShelfVault\` |
| Windows 起動時自動起動（有効時のみ） | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`DeskShelf`) |

> [!WARNING]
> **アンインストール前の注意**  
> デスクトップから退避中の項目がある場合、アプリを削除する前にシステムトレイの **「退避中のデスクトップ項目をすべて戻す」** を実行してデスクトップへ復元してください。

---

## 🛠️ 開発・ビルド手順 (Development & Build)

### 前提条件 (Prerequisites)

- Windows 10 / 11 + [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Node.js（`release-it` によるリリース作業を行う場合のみ）

### ローカル実行・テスト・ビルド

```cmd
:: デバッグ実行（または run.bat）
dotnet run

:: ユニットテスト実行
dotnet test Tests\DeskShelf.Tests\DeskShelf.Tests.csproj -c Release

:: 単一実行ファイル（dist\DeskShelf.exe）のビルド（または build.bat）
dotnet publish DeskShelf.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ./dist

:: インストーラー（dist\release\DeskShelf_<version>_win-x64_setup.exe）のビルド（Inno Setup 6 が必要）
build-installer.bat
```

---

## 🚢 リリース & CI/CD 構成 (Release & CI/CD)

### CI（`.github/workflows/ci.yml`）

`main` / `master` への push および Pull Request 時に `windows-latest` ランナーで以下を自動検証します。

- `package.json` と `DeskShelf.csproj` のバージョン同期チェック（`node scripts/sync-version.mjs --check`）
- xUnit ユニットテスト（`dotnet test`）
- 単一実行ファイル（`dist/DeskShelf.exe`）および Inno Setup インストーラーのビルド検証

### リリースフロー（`release-it` + `.github/workflows/release.yml`）

mac 版（`mac-desk-shelf`）と同じ `release-it` ワークフローを採用しています。

1. 初回のみツールをインストールします：
   ```bash
   npm install
   ```
2. `release-it` を実行してバージョン更新・`DeskShelf.csproj` への自動同期・タグ作成・GitHub Release 作成を行います：
   ```bash
   # 通常リリース
   npm run release

   # プレリリース（beta）
   npm run release:beta
   ```
3. `v*` タグの push をトリガーに GitHub Actions の `Release` ワークフローが自動起動します：
   - ユニットテスト実行後、インストーラー（`DeskShelf_<version>_win-x64_setup.exe`）・軽量版 ZIP（`DeskShelf_<version>_win-x64.zip`）・ランタイム同梱版 ZIP（`DeskShelf_<version>_win-x64_standalone.zip`）・`SHA256SUMS.txt` を自動ビルドし、GitHub Release のアセットとして添付します。

---

## 📂 プロジェクト構成

```text
win-desk-shelf/
├── .github/workflows/
│   ├── ci.yml                   # Windows CI（バージョン整合・テスト・ビルド検証）
│   └── release.yml              # タグ push による自動ビルド & GitHub Release 添付
├── .release-it.json             # release-it バージョン管理設定
├── package.json                 # リリーススクリプト定義
├── scripts/
│   └── sync-version.mjs         # package.json <-> DeskShelf.csproj バージョン同期スクリプト
├── DeskShelf.csproj             # .NET 8 WPF プロジェクト定義
├── app.manifest                 # PerMonitorV2 高 DPI 対応マニフェスト
├── Assets/
│   ├── AppIcon.ico              # Windows マルチ解像度アプリアイコン
│   └── AppIcon.png              # 1024px マスターアイコン
├── Models.cs                    # シェルフ・アイテム・配置・テーマ定義
├── AppSettings.cs               # アプリ設定永続化 (settings.json)
├── DesktopVaultManager.cs       # デスクトップ項目の自動退避 & 復元 (.DeskShelfVault)
├── ElevatedCommonDesktopCleaner.cs # 共通デスクトップ (Public\Desktop) 用のオンデマンド UAC 削除ヘルパー
├── CommonDesktopMigrateWindow.xaml / .cs # 共通デスクトップの一括整理（個人移行・シェルフ取り込み）ダイアログ
├── DisplayLayoutManager.cs      # マルチディスプレイ識別 & 配置解決エンジン
├── UpdateChecker.cs             # GitHub Releases 自動確認 & 通知ダイアログ
├── ShelfStore.cs                # 状態管理・JSON 永続化・ディスプレイ変更監視
├── ShelfWindow.xaml / .cs       # シェルフ UI・カスタマイズポップオーバー・多辺リサイズ・D&D
├── Win32Helper.cs               # Win32 API (Z-order Hook, Acrylic, DisplayConfig, Icon, Registry)
├── App.xaml / .cs               # システムトレイ常駐・通知・メニュー管理
├── Tests/DeskShelf.Tests/       # xUnit ユニットテスト群
├── installer/
│   └── DeskShelf.iss            # Inno Setup 6 インストーラー定義
├── build.bat / build-installer.bat / run.bat  # ローカルビルド・起動スクリプト
├── LICENSE                      # MIT License
└── README.md
```

---

## 📄 ライセンス (License)

[MIT License](LICENSE) © 2026 blue1st
