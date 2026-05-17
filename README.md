# COM3D2 回想モード全解放 MOD

**バージョン**: v1.1.0

回想モードの閲覧済みフラグ・実績チェックを取り除き、すべてのイベントを再生できるようにするMODです。

---

## 必要環境

- カスタムオーダーメイド3D2（COM3D2）本体
- [Sybaris](https://github.com/denikson/Sybaris)（別途導入済みであること）

本MODにSybarisは同梱していません。

---

## インストール

以下の2ファイルをゲームインストールフォルダに配置してください。

```
COM3D2 (ゲームルート)
├── Sybaris/
│   └── COM3D2.RecollectionUnlock.Patcher.dll   ← ここに配置
└── Sybaris/UnityInjector/
    └── COM3D2.RecollectionUnlock.Plugin.dll      ← ここに配置
```

配置後、ゲームを起動すれば有効になります。

---

## 機能

### 回想フラグの解放（パッチャー）

ゲーム起動時に `Assembly-CSharp.dll` を動的書き換えして、以下のチェックをすべて無効化します。

| 対象 | 効果 |
|------|------|
| フリーモード「ストーリー」「日常」 | 閲覧済みフラグなしで再生可能 |
| フリーモード「プライベートモード」 | KAGスクリプト通過記録なしで再生可能 |
| フリーモード「Hイベント」 | 夜伽実績なしで再生可能 |
| フリーモード「ライフモード」 | 実行回数なしで再生可能 |
| 夜伽スキル（個人別ブロック） | メイドの性格による制限を解除 |
| 夜伽スキル（個人タイプ制限） | スキルの性格タイプ制限を解除 |
| 夜伽スキル（メイドステータス制限） | 関係値・クラス等の制限を解除 |

### 夜伽スキル・性癖の一時付与（プラグイン）

夜伽シーン（SceneYotogi）への入場時に：
- 未取得の夜伽スキルを一時的に追加（ファイルが存在するもののみ）
- 未取得の性癖を一時的に付与

夜伽シーンを退場すると元の状態に戻ります。

---

## セーブデータへの影響

**ありません。**

スキルおよび性癖はSceneYotogiへの入場時にのみ一時追加され、退場時にロールバックされます。ゲームのセーブタイミング（日常シーンへの復帰後）には既に元の状態に戻っているため、セーブデータには書き込まれません。

---

## 注意事項

- DLCが未インストールのスキルは自動的に除外されます（暗転防止）
- `Sybaris/RecollectionUnlock.log` にパッチ適用ログが出力されます（動作確認用）

---

## アンインストール

以下の2ファイルを削除するだけです。MOD導入前の状態に戻ります。

```
Sybaris/COM3D2.RecollectionUnlock.Patcher.dll
Sybaris/UnityInjector/COM3D2.RecollectionUnlock.Plugin.dll
```

---

## ビルド方法

Visual Studio 2022 の csc.exe を使用します。

```powershell
# パッチャー
& "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe" `
  /target:library /optimize+ /nologo /langversion:7.3 `
  /reference:"<ゲームルート>\Sybaris\Mono.Cecil.dll" `
  /out:"<ゲームルート>\Sybaris\COM3D2.RecollectionUnlock.Patcher.dll" `
  "COM3D2.AllRecollection.Patcher\Patcher.cs"

# プラグイン
& "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe" `
  /target:library /optimize+ /nologo /langversion:7.3 `
  /reference:"<ゲームルート>\Sybaris\UnityInjector.dll" `
  /reference:"<ゲームルート>\COM3D2x64_Data\Managed\Assembly-CSharp.dll" `
  /reference:"<ゲームルート>\COM3D2x64_Data\Managed\Assembly-CSharp-firstpass.dll" `
  /reference:"<ゲームルート>\COM3D2x64_Data\Managed\UnityEngine.dll" `
  /out:"<ゲームルート>\Sybaris\UnityInjector\COM3D2.RecollectionUnlock.Plugin.dll" `
  "COM3D2.AllRecollection.Plugin\AllRecollectionPlugin.cs"
```

---

## 免責事項

- このMODはKISSサポート対象外です。
- 本MODの利用により問題が発生しても、KISSは一切の責任を負いません。
- カスタムオーダーメイド3D2を正規に購入された方のみ利用可能です。

KISS公式MOD規約: http://kisskiss.tv/kiss/diary.php?no=558
