# COM3D2 回想モード全解放 MOD

**バージョン**: v1.1.0

回想モードの閲覧済みフラグ・実績チェックを取り除き、すべてのイベントを再生できるようにするMODです。
イベントを追加するわけではなく、回想に設定された再生条件を無効化するものなので、追加していないDLCのイベントは再生されません。
端的に言うと、回想でバージン系イベントも見れるようになるMODです。

---

## 必要環境

- カスタムオーダーメイド3D2（COM3D2）本体
- [Sybaris](https://seesaawiki.jp/com3d2_kaizou_info/d/%a5%d7%a5%e9%a5%b0%a5%a4%a5%f3)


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

回想>夜伽への入場時に：

- 未取得の夜伽スキルを一時的に追加
- 未取得の性癖を一時的に付与

夜伽を退場すると元の状態に戻ります。

---

## セーブデータへの影響

**ありません。**

スキルおよび性癖は夜伽への入場時にのみ一時追加され、退場時にロールバックされます。ゲームのセーブタイミング（日常シーンへの復帰後）には既に元の状態に戻っているため、セーブデータには書き込まれません。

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

## 免責事項 作者

- 本MODの利用により問題が発生しても、作者は一切の責任を負いません。
- サポートは基本的に受け付けません。作者が欲しい機能を作者が実装しただけだからです。
- 致命的な問題があった場合は、下記のSNSからコンタクトを取ってください。
  - [BlueSky](https://bsky.app/profile/lattatta.bsky.social)

## 免責事項 KISS

・原作がMOD作成者にある場合、又は、原作が「カスタムメイド3D2」のみに存在する内部データの場合、又は、原作が「カスタムメイド3D2」と「カスタムオーダーメイド3D2」の両方に存在する内部データの場合。
※MODはKISSサポート対象外です。
※MODを利用するに当たり、問題が発生してもKISSは一切の責任を負いかねます。
※「カスタムメイド3D2」か「カスタムオーダーメイド3D2」か「CR EditSystem」を購入されている方のみが利用できます。
※「カスタムメイド3D2」か「カスタムオーダーメイド3D2」か「CR EditSystem」上で表示する目的以外の利用は禁止します。
※これらの事項は http://kisskiss.tv/kiss/diary.php?no=558 を優先します。

・原作が「カスタムオーダーメイド3D2(GP01含む)」の内部データのみにある場合。
※MODはKISSサポート対象外です。
※MODを利用するに当たり、問題が発生してもKISSは一切の責任を負いかねます。
※「カスタムオーダーメイド3D2」か「CR EditSystem」をを購入されている方のみが利用できます。
※「カスタムオーダーメイド3D2」か「CR EditSystem」上で表示する目的以外の利用は禁止します。
※「カスタムメイド3D2」上では利用しないで下さい。
※これらの事項は http://kisskiss.tv/kiss/diary.php?no=558 を優先します。

・原作が「CR EditSystem」の内部データのみにある場合。
※MODはKISSサポート対象外です。
※MODを利用するに当たり、問題が発生してもKISSは一切の責任を負いかねます。
※「CR EditSystem」を購入されている方のみが利用できます。
※「CR EditSystem」上で表示する目的以外の利用は禁止します。
※「カスタムメイド3D2」「カスタムオーダーメイド3D2」上では利用しないで下さい。
※これらの事項は http://kisskiss.tv/kiss/diary.php?no=558 を優先します。