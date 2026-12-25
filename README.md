<p align="center">
  <img src="Assets/AppIcon.png" width="128" height="128" alt="DeskShelf App Icon">
</p>

<h1 align="center">DeskShelf for Windows</h1>

<p align="center">
  <b>Windows デスクトップ上のファイル・フォルダ・アプリをスッキリ整理するネイティブ常駐シェルフアプリ</b>
</p>

<p align="center">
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
  - シェルフから外す／シェルフを削除する／トレイメニューから一括復元すると、元のデスクトップへ自動で戻ります（同名項目がある場合は `(2)` の連番リネームで上書きを防止）。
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

## 💻 動作環境

- **OS**: Windows 10 (バージョン 1809 以降) / Windows 11
- **ランタイム**: .NET 8.0 Desktop Runtime（または .NET 8 SDK）

---

## 🚀 ビルド・テスト・実行方法

### 1. すぐに実行する場合（開発用）

```cmd
dotnet run
```
または `run.bat` をダブルクリックします。

### 2. ユニットテストの実行

```cmd
dotnet test Tests\DeskShelf.Tests\DeskShelf.Tests.csproj -c Release
```

### 3. 単一実行ファイル（`DeskShelf.exe`）を生成する場合

```cmd
dotnet publish DeskShelf.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ./dist
```
または `build.bat` をダブルクリックすると、テスト実行後に `./dist/DeskShelf.exe` が生成されます。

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

## 📂 プロジェクト構成

```text
win-icon-fix/
├── DeskShelf.csproj             # .NET 8 WPF プロジェクト定義
├── app.manifest                 # PerMonitorV2 高 DPI 対応マニフェスト
├── Assets/
│   ├── AppIcon.ico              # Windows マルチ解像度アプリアイコン
│   └── AppIcon.png              # 1024px マスターアイコン
├── Models.cs                    # シェルフ・アイテム・配置・テーマ定義
├── AppSettings.cs               # アプリ設定永続化 (settings.json)
├── DesktopVaultManager.cs       # デスクトップ項目の自動退避 & 復元 (.DeskShelfVault)
├── DisplayLayoutManager.cs      # マルチディスプレイ識別 & 配置解決エンジン
├── UpdateChecker.cs             # GitHub Releases 自動確認 & 通知ダイアログ
├── ShelfStore.cs                # 状態管理・JSON 永続化・ディスプレイ変更監視
├── ShelfWindow.xaml / .cs       # シェルフ UI・カスタマイズポップオーバー・多辺リサイズ・D&D
├── Win32Helper.cs               # Win32 API (Z-order Hook, Acrylic, DisplayConfig, Icon, Registry)
├── App.xaml / .cs               # システムトレイ常駐・通知・メニュー管理
├── Tests/DeskShelf.Tests/       # xUnit ユニットテスト群
├── .github/workflows/           # Windows CI / Release ワークフロー
├── build.bat / run.bat          # ローカルビルド・起動スクリプト
├── LICENSE                      # MIT License
└── README.md
```

---

## 📄 ライセンス (License)

[MIT License](LICENSE) © 2026 blue1st
