using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

// 本編の夜伽前の「飲み会話」（nom_main_0001.ks から呼ばれる ?_NOM_xxxx）を、
// 回想の「一般」タブに追加する。
//
// - 一覧への追加：FreeModeItemEveryday の静的な一覧（DataDic[Nitijyou]）に項目を足す。
// - 性格の絞り込み：所持している性格（Personal.GetAllDatas(true)）のうち、会話ファイルがゲームのファイルシステムで読めるものだけを対象にする
//   （未購入の DLC は、arc が置かれていても暗号化されたままで読めない）。
// - 背景：COM の性格の会話ファイルの多くは自分で背景（place）を用意する。用意しないもの
//   （COM の性格の劇場の会話の多く・旧作の性格の会話）は、本編では呼び出し元が place.ks の *飲み＿劇場 を用意している。
//   回想では、会話が始まるときにプラグインが同じ処理をゲームの KAG（ScriptManager.tmp_kag）で実行する。
// - BGM・好感度：本編では呼び出し元が BGM を鳴らし、会話の中で好感度が上がる。
//   回想では、プラグインが再生中に場所の BGM を鳴らし、再生が終わったら好感度（と TmpFlag）を元に戻す。
// - 終わりの暗転：COM の性格の会話は自分で暗転して終わる。旧作の性格の会話は明るいまま終わり、本編では
//   呼び出し元が暗転する。回想では、会話が終わった時点で画面が暗くなければ、一覧へ戻る処理（メイドの位置などの
//   リセット）の前にプラグインが暗転する。
public class NomRecollection
{
    const string SceneFreeModeSelect = "SceneFreeModeSelect";

    // 劇場の背景の用意（nom_main_0001.ks の劇場：@call file="place" label="*飲み＿劇場" のあとの3行）
    // （@MotionScript file="h_kaiwaR_001" label=*ソファーで会話 / @face maid=0 name=微笑み /
    //  @EyeToCamera maid=0 move=顔を向ける。日本語を KAG に文字列で渡さないよう、タグに相当する処理を C# で呼ぶ）
    const string TheaterMotionFile  = "h_kaiwaR_001.ks";
    const string TheaterMotionLabel = "*ソファーで会話";
    const string TheaterFaceName    = "微笑み";

    // place.ks の *飲み＿劇場 を読めなかったときに使う内容（2026-12 時点の place.ks と同じ）
    const string TheaterPlaceFallback =
        "@SetBg file=Theater\n" +
        "@PhisicsHit maid=0 height=-0.79\n" +
        "@AllPos x=-0.573 y=-0.8199 z=9.808 rx=0 ry=180 rz=0 blend=0\n" +
        "@Camera cx=-0.4469824 cy=-0.3338341 cz=10.04442 radius=1.6 rx=-1169.819 ry=9.378846\n" +
        "@LightMain rx=18.03483 ry=267.0851 rz=70.1825 intensity=0.95\n";

    // place.ks の *飲み＿劇場 から取り出してよい命令（どれも待ちを返さない）
    static readonly string[] TheaterPlaceTags = { "setbg", "phisicshit", "allpos", "camera", "lightmain" };

    // "*飲み＿劇場" の CP932 のバイト列（ゲームに CP932 の変換が無いため、バイト列のまま探す）
    static readonly byte[] TheaterLabelCp932 = { 0x2A, 0x88, 0xF9, 0x82, 0xDD, 0x81, 0x51, 0x8C, 0x80, 0x8F, 0xEA };

    // 追加する項目の ID。公式（recollection_normal2.nei）は 453200 までなので、離れた範囲を使う。
    // ID = IdBase + 性格の ID × IdPerPersonal + BuildDefs() での位置
    const int IdBase        = 9100000;
    const int IdPerPersonal = 100;

    // パッチの適用確認に使うフラグ名（どのメイド・プレイヤーにも立たない名前）
    const string ProbeFlagName = "RecollectionUnlock_NOM_probe";

    // 回想の一覧での性格の表記（recollection_normal2.nei の公式項目「無垢-警戒-会話イベント in レストラン」や
    // 説明文「警戒状態の無垢タイプ会話イベント。」の表記。キーは Personal.Data.uniqueName）
    static readonly Dictionary<string, string> PersonalLabels = new Dictionary<string, string>
    {
        { "Pure",      "純真" },
        { "Cool",      "クーデレ" },
        { "Pride",     "ツンデレ" },
        { "Yandere",   "ヤンデレ" },
        { "Anesan",    "お姉ちゃん" },
        { "Genki",     "ボクっ娘" },
        { "Sadist",    "ドＳ" },
        { "Muku",      "無垢" },
        { "Majime",    "真面目" },
        { "Rindere",   "凜デレ" },
        { "Silent",    "文学少女" },
        { "Devilish",  "小悪魔" },
        { "Ladylike",  "おしとやか" },
        { "Secretary", "メイド秘書" },
        { "Sister",    "ふわふわ妹" },
        { "Curtness",  "無愛想" },
        { "Missy",     "お嬢様" },
        { "Childhood", "幼馴染" },
        { "Masochist", "ド変態ドM" },
        { "Crafty",    "腹黒" },
        { "Friendly",  "気さく" },
        { "Dame",      "淑女" },
        { "Gal",       "ギャル" },
    };

    static string PersonalLabel(MaidStatus.Personal.Data p)
    {
        string label;
        if (!string.IsNullOrEmpty(p.uniqueName) && PersonalLabels.TryGetValue(p.uniqueName, out label)) return label;
        // 表に無い性格（今後の DLC など）は、ゲーム内の表示名を使う
        return !string.IsNullOrEmpty(p.drawName) ? p.drawName : p.uniqueName;
    }

    enum Place { Restaurant, Cafe, Bar, Theater }

    static string PlaceName(Place p)
    {
        switch (p)
        {
            case Place.Restaurant: return "レストラン";
            case Place.Cafe:       return "カフェ";
            case Place.Bar:        return "バーラウンジ";
            default:               return "劇場";
        }
    }

    // nom_main_0001.ks で各場所に入るときに鳴らしている BGM
    static string PlaceBgm(Place p)
    {
        switch (p)
        {
            case Place.Restaurant: return "BGM014.ogg";
            case Place.Cafe:       return "BGM009.ogg";
            case Place.Bar:        return "BGM013.ogg";
            default:               return "BGM015.ogg";
        }
    }

    class Def
    {
        public Place  place;
        public string relation;  // 表示用の関係名（公式の説明文の表記：お近づき・信頼・恋人・恋人プラス・警戒）
        public string number;    // 0001, K0004, T0026 など
        public bool   legacy;    // true: 旧作の性格（移籍メイド）用、false: COM の性格用
        public Def(Place place, string relation, string number, bool legacy)
        {
            this.place = place; this.relation = relation; this.number = number; this.legacy = legacy;
        }
    }

    // nom_main_0001.ks の分岐（*top / *top2 が COM の性格、*top3 が移籍メイド）から作った一覧。
    // 警戒の K0001〜K0003 は公式の回想に登録済みのため含めない。
    static List<Def> BuildDefs()
    {
        var list = new List<Def>();
        Action<Place, string, bool, string[]> add = (place, rel, legacy, nums) =>
        {
            foreach (var n in nums) list.Add(new Def(place, rel, n, legacy));
        };

        // COM の性格
        add(Place.Restaurant, "お近づき", false, new[] { "0001" });
        add(Place.Restaurant, "信頼",     false, new[] { "0004", "0005" });
        add(Place.Restaurant, "恋人",     false, new[] { "0012", "0013" });
        add(Place.Restaurant, "恋人プラス", false, new[] { "0026", "0032", "0035", "0036" });
        add(Place.Cafe,       "お近づき", false, new[] { "0002" });
        add(Place.Cafe,       "信頼",     false, new[] { "0006", "0007" });
        add(Place.Cafe,       "恋人",     false, new[] { "0014", "0015", "0016" });
        add(Place.Cafe,       "恋人プラス", false, new[] { "0029", "0030", "0033", "0034" });
        add(Place.Bar,        "お近づき", false, new[] { "0003" });
        add(Place.Bar,        "信頼",     false, new[] { "0008", "0009", "0010", "0011" });
        add(Place.Bar,        "恋人",     false, new[] { "0017", "0018", "0019", "0020", "0021", "0022" });
        add(Place.Bar,        "恋人プラス", false, new[] { "0027", "0028", "0031" });
        add(Place.Theater,    "お近づき", false, new[] { "0023" });
        add(Place.Theater,    "信頼",     false, new[] { "0024" });
        add(Place.Theater,    "恋人",     false, new[] { "0025" });
        add(Place.Theater,    "恋人プラス", false, new[] { "0037" });
        add(Place.Theater,    "警戒",     false, new[] { "K0004" });

        // 旧作の性格（移籍メイド。劇場で関係ごとにランダムに選ばれる）
        add(Place.Theater, "お近づき", true, new[] { "0001", "0002", "0003", "0004", "0005", "0006", "0007", "0008" });
        add(Place.Theater, "信頼",     true, new[] { "0009", "0010", "0011", "0012", "0013", "0014", "0015", "0016", "0017", "0018" });
        add(Place.Theater, "恋人",     true, new[] { "0019", "0020", "0021", "0022", "0023", "0024", "0025",
                                                     "T0026", "T0027", "T0028", "T0029", "T0030" });
        return list;
    }

    // --- 状態

    bool injected = false;

    // 劇場の背景を用意済みの会話ファイル（同じ再生で二重に用意しない。一覧へ戻ったら消す）
    string theaterPreparedFor = null;

    // KAG が実行するファイル名（小文字・拡張子なし・性格置換後）→ 場所。回想の再生を見分けるのに使う
    readonly Dictionary<string, Place> playFiles = new Dictionary<string, Place>();

    // 背景を自分で用意しない劇場の会話（ファイル名は playFiles と同じ形）→ 最初の台詞より前にある命令
    readonly Dictionary<string, Prelude> theaterFiles = new Dictionary<string, Prelude>();

    // いま再生している（最後に始まった）飲み会話のファイル。一覧へ戻る命令（@FreeRestoreBackupData）で消す
    string talkFile = null;

    // 会話が終わって一覧へ戻る命令（@FreeRestoreBackupData）への割り込み（終わりの暗転）
    readonly TagHook restoreTagHook;
    bool restoreTagHookTried = false;  // このシーンで試したか（失敗しても繰り返さない）

    // 会話の最初の台詞の命令（@talk）への割り込み（劇場の明転が終わるまで待つ）
    readonly TagHook talkTagHook;

    // 公式の一覧を作れなかったことをログに出したか（シーンごとにやり直すので、ログは1回だけにする）
    bool listNotReadyLogged = false;

    // place.ks の *飲み＿劇場 の命令（改行区切り。TryInject で読む）
    string theaterPlaceScript = TheaterPlaceFallback;

    // ADV の KAG のシナリオ読み込みの通知に登録したか（登録先の KagScript）
    KagScript hookedKag = null;
    readonly KagScript.OnScenarioLoadCallBack scenarioLoadCallback;

    // 回想の一覧のシーンにいるか
    bool inFreeModeSelect = false;
    bool watchFailed      = false;   // 監視で例外が出たか（出たらこのシーンの間は監視しない）
    string lastRawFile    = null;    // 前のフレームで KAG が返したファイル名（正規化前）
    readonly Action watchAction;     // 毎フレームのデリゲート生成を避けるためのキャッシュ

    public NomRecollection()
    {
        watchAction = WatchPlayback;
        scenarioLoadCallback = OnAdvScenarioLoad;
        restoreTagHook = new TagHook("freerestorebackupdata", OnFreeRestoreTag);
        talkTagHook    = new TagHook("talk", OnFirstTalkTag);
    }

    // 再生中の回想（追加した項目）の状態
    bool   sessionActive = false;
    string pendingBgm    = null;
    float  bgmAt         = 0f;
    readonly Dictionary<string, int> likabilityBackup = new Dictionary<string, int>();
    Dictionary<string, int> tmpFlagBackup = null;

    // --- シーンの切り替わり

    public void OnLevelWasLoaded(string scene)
    {
        // 再生中のままシーンが変わった場合の後始末（通常は一覧へ戻った時点で終わっている）
        if (sessionActive) EndSession();

        if (!injected) Guard("飲み会話の項目追加", TryInject);

        inFreeModeSelect = (scene == SceneFreeModeSelect);
        theaterPreparedFor = null;
        talkFile         = null;
        CancelFirstTalkWait();
        restoreTagHookTried = false;
        Guard("会話の終わりの割り込みの後始末", restoreTagHook.Forget);
        watchFailed      = false;
        lastRawFile      = null;
    }

    // 一般タブの回想の再生は、シーンを切り替えずに SceneFreeModeSelect の中で行われる
    // （FreeModeSceneSelectBase.OnClickOk → WfScreenMoveChildren.OnFinish が ADV の KAG を
    // FreeModeMain.ks の *シーン再生_一般 へ飛ばし、@call で会話を呼び、@FreeCall で一覧へ戻る）。
    // そのため、ADV の KAG が実行中のファイル名を毎フレーム見て、再生の始まりと終わりを見分ける。
    public void Update()
    {
        if (inFreeModeSelect && injected && !restoreTagHookTried && playFiles.Count > 0)
            Guard("一覧へ戻る命令への割り込み", HookRestoreTag);

        if (inFreeModeSelect && injected && playFiles.Count > 0 && !watchFailed)
        {
            HookScenarioLoad();
            // 例外が出たら、このシーンにいる間は監視をやめる（毎フレーム同じエラーをログに出さないため）
            if (!Guard("飲み会話の再生の監視", watchAction)) watchFailed = true;
        }
        else if (inFreeModeSelect && watchFailed && theaterPreparedFor != null && Time.frameCount % 10 == 0)
        {
            // 監視が止まっていても、FreeModeMain.ks に戻ったかだけは時々見る（次の再生で劇場の背景を用意できるように）。
            // 確かめられないときは忘れる（二重に用意するほうが、暗転したまま固まるより安全）
            try
            {
                var sm = GameMain.Instance.ScriptMgr;
                if (NormalizeFileName(sm.adv_kag.kag.GetCurrentFileName()) == "freemodemain") theaterPreparedFor = null;
            }
            catch { theaterPreparedFor = null; }
        }

        if (pendingBgm == null) return;
        // 念のため少し待ってから鳴らす（一覧で決定したときの BGM の 0.3 秒のフェードアウトと重ならないように。
        // 決定から会話の開始までには一覧の画面のフェードアウトも挟む）
        if (Time.realtimeSinceStartup < bgmAt) return;
        string bgm = pendingBgm;
        pendingBgm = null;
        Guard("BGM 再生", () => GameMain.Instance.SoundMgr.PlayBGM(bgm, 1f, true));
    }

    void WatchPlayback()
    {
        var sm = GameMain.Instance.ScriptMgr;
        if (sm == null || sm.adv_kag == null || sm.adv_kag.kag == null) return;
        string raw = sm.adv_kag.kag.GetCurrentFileName();
        if (raw == lastRawFile) return;  // 前のフレームと同じなら何もしない
        lastRawFile = raw;
        // GetCurrentFileName の形式はネイティブ側で決まるため、変わったときだけ記録して実機で確かめられるようにする
        Debug.Log("[RecollectionUnlock] 一覧の画面で KAG の実行ファイルが変わりました: " + (raw ?? "(null)"));
        string file = NormalizeFileName(raw);
        if (string.IsNullOrEmpty(file)) return;

        Place place;
        if (playFiles.TryGetValue(file, out place))
        {
            // ここで見つかるのは、会話ファイルの最初の待ちまで進んだあと（最初の台詞より前の命令は実行済み）
            talkFile = file;
            if (!sessionActive) RecheckRestoreHook();
            // 記録に失敗しても、劇場の背景の用意（明転を含む）は行う。失敗したら、毎フレーム繰り返さないよう監視をやめる
            if (!sessionActive && !TryStartSession(file, place, false)) watchFailed = true;
            PrepareTheater(file, false);  // 通知で用意済みなら何もしない
        }
        else if (file == "freemodemain")
        {
            // 会話から FreeModeMain.ks へ戻った（このあと @FreeCall で一覧へ戻る）
            if (sessionActive) EndSession();
            theaterPreparedFor = null;
            CancelFirstTalkWait();
        }
    }

    // パスと拡張子を外し、小文字にする
    static string NormalizeFileName(string file)
    {
        if (string.IsNullOrEmpty(file)) return file;
        int slash = Math.Max(file.LastIndexOf('/'), file.LastIndexOf('\\'));
        if (slash >= 0) file = file.Substring(slash + 1);
        if (file.EndsWith(".ks", StringComparison.OrdinalIgnoreCase)) file = file.Substring(0, file.Length - 3);
        return file.ToLowerInvariant();
    }

    // ADV の KAG がシナリオを読み込んだ（@call で会話ファイルへ移った）ときの通知に登録する。
    // 通知は会話ファイルの1行目を実行する前に来るので、劇場の背景をそこで用意する
    // （本編・前の版の呼び出し用 .ks と同じ順番：背景 → 会話ファイルの最初の命令）。
    // 通知が来ない場合も、毎フレームの監視で見つけた時点で用意する（WatchPlayback）。
    void HookScenarioLoad()
    {
        var sm = GameMain.Instance.ScriptMgr;
        if (sm == null || sm.adv_kag == null || sm.adv_kag.kag == null) return;
        var kag = sm.adv_kag.kag;
        if (object.ReferenceEquals(kag, hookedKag)) return;
        var list = kag.onScenarioLoadEventList;
        if (list == null) return;
        if (!list.Contains(scenarioLoadCallback)) list.Add(scenarioLoadCallback);
        hookedKag = kag;
    }

    // ネイティブ（KAG）から呼ばれるので、例外を外へ出さない
    void OnAdvScenarioLoad(string file_name, string label_name)
    {
        try
        {
            // 背景を自分で用意しない会話は暗転したまま始まり、（C1 の 0023 を除いて）明転できるのはプラグインだけなので、監視や記録の失敗、
            // 前の再生の終了の取りこぼし（sessionActive が残っている）があっても背景の用意は行う
            if (!inFreeModeSelect || !injected) return;
            string file = NormalizeFileName(file_name);
            if (string.IsNullOrEmpty(file)) return;
            if (file == "freemodemain") { theaterPreparedFor = null; CancelFirstTalkWait(); return; }  // 会話から戻った（通知が来る場合）
            Place place;
            if (!playFiles.TryGetValue(file, out place)) return;
            talkFile = file;
            if (!sessionActive) RecheckRestoreHook();
            if (!sessionActive && !watchFailed) TryStartSession(file, place, true);
            PrepareTheater(file, true);
        }
        catch (Exception e)
        {
            Debug.LogError("[RecollectionUnlock] 飲み会話のシナリオ読み込みの通知 失敗: " + e);
        }
    }

    // --- KAG の命令への割り込み

    // KagScript は同じ名前の命令を二重に登録できないため、登録済みの処理（TagCallBackData.delegate_object）を
    // 差し替える。元の処理（ゲーム、またはほかの MOD）は、割り込みの中から必ず呼ぶ。
    class TagHook
    {
        const BindingFlags IF = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        readonly string tagName;
        readonly KagScript.KagTagCallBack replacement;
        object    entry     = null;   // 差し替えた登録
        KagScript hookedKag = null;
        ulong     hookedKey = 0;
        FieldInfo fDelegate = null;
        bool      installed = false;

        public KagScript.KagTagCallBack Original { get; private set; }

        public TagHook(string tagName, KagScript.KagTagCallBack replacement)
        {
            this.tagName = tagName; this.replacement = replacement;
        }

        // 差し替える。できなければ例外を出す（何も変えない）。
        // 差し替え済みなら、外されたとわかるときだけ差し替え直す。今の処理が、差し替える前の処理そのもの（書き戻し）か、
        // ゲーム自身の処理（書き戻し・登録し直し）なら、その先にこちらは居ないので、外れたとわかる。
        // それ以外（ほかの MOD の処理）は、こちらを包んでいるかどうかを見分けられないので触らない
        // （包まれているのに差し替え直すと、互いに呼び合って止まらなくなる）
        public void Install(KagScript kag)
        {
            ulong key = kag.GetKey(tagName);
            object e = FindEntry(kag, key);
            if (e == null) throw new Exception(tagName + " が登録されていません");
            var f = e.GetType().GetField("delegate_object", IF);
            var current = f == null ? null : f.GetValue(e) as KagScript.KagTagCallBack;
            if (current == null) throw new Exception(tagName + " の処理を取得できません");
            if (Unwrap(current) == replacement) return;  // 差し替え済み
            if (installed && object.ReferenceEquals(kag, hookedKag) && !IsRemoved(e, current)) return;
            Original = current; entry = e; fDelegate = f; hookedKag = kag; hookedKey = key;
            f.SetValue(e, replacement);
            installed = true;
        }

        // 元に戻す。差し替えたあとでほかの MOD がさらに差し替えていたら、その処理の先にこちらが残っているかもしれないので、
        // 差し替え済みのままにする（外されたとわかるときは、次の Install が差し替え直す）
        public void Uninstall()
        {
            if (!installed) return;
            object e = FindEntry(hookedKag, hookedKey);
            var current = e == null ? null : fDelegate.GetValue(e) as KagScript.KagTagCallBack;
            if (!object.ReferenceEquals(e, entry) || current != replacement) return;
            fDelegate.SetValue(entry, Original);
            installed = false;
        }

        // シーンが変わったときに呼ぶ。ゲームが登録を消していれば忘れ、次の Install で新しい登録をそのまま差し替える
        // （ほかの MOD が先に差し替えていても、その処理の先にこちらは居ない）。登録が残っていれば何もしない
        public void Forget()
        {
            if (installed && !object.ReferenceEquals(FindEntry(hookedKag, hookedKey), entry)) installed = false;
        }

        // key は kag.GetKey(tagName)。ネイティブを呼ぶので、差し替えたときの値を覚えて使う（破棄後の kag で呼ばないように）
        static object FindEntry(KagScript kag, ulong key)
        {
            var fList = typeof(KagScript).GetField("tag_callbacl_list_", IF);
            var list  = fList == null ? null : fList.GetValue(kag) as IDictionary;
            if (list == null) throw new Exception("KagScript の命令の一覧がありません");
            return list.Contains(key) ? list[key] : null;
        }

        // 差し替えたあとで、こちらが外されたとわかるか（Install の説明を参照）
        bool IsRemoved(object e, KagScript.KagTagCallBack current)
        {
            current = Unwrap(current);
            if (current == replacement) return false;
            if (object.ReferenceEquals(e, entry) && current == Unwrap(Original)) return true;
            return current.GetInvocationList().Length == 1
                && current.Method.DeclaringType != null
                && current.Method.DeclaringType.Assembly == typeof(ScriptManager).Assembly;
        }

        // KagScript.AddTagCallBack は、渡された処理を Invoke で1枚包んで登録する。包みを外して、中の処理を見る
        // （包んだままだと、ほかの MOD の処理もゲームの型のメソッドに見える）
        static KagScript.KagTagCallBack Unwrap(KagScript.KagTagCallBack d)
        {
            while (d != null && d.GetInvocationList().Length == 1 && d.Target is KagScript.KagTagCallBack && d.Method.Name == "Invoke")
                d = (KagScript.KagTagCallBack)d.Target;
            return d;
        }
    }

    // --- 最初の台詞の待ち

    // 本編は劇場の明転（0.5 秒）が終わってから会話に入る。回想ではシナリオ読み込みの通知の中で明転を始めるが、
    // 通知では KAG を待たせられないので、会話ファイルの最初の @talk に割り込んで待たせる。@talk は名前とボイスを
    // 覚えてメッセージウィンドウを開くだけで、台詞の文字とボイスは次の @hitret で出る（ウィンドウは本編でも
    // 明転の前から開いている）。対象の会話は、最初の @talk より前に待ちが無い。
    // @talk はゲームのどの会話でも使うので、背景を用意した再生の間だけ差し替え、最初の1回で元に戻す。
    bool waitFirstTalk = false;

    bool OnFirstTalkTag(KagTagSupport tag_data)
    {
        bool wait = talkTagHook.Original(tag_data);
        if (!waitFirstTalk) return wait;
        bool fading = false;
        Guard("最初の台詞の待ち", () =>
        {
            CancelFirstTalkWait();
            if (GameMain.Instance.MainCamera.GetFadeState() != CameraMain.FadeState.ProcIn) return;
            GameMain.Instance.ScriptMgr.adv_kag.SetFadeWait(true);  // 明転が終わると、ゲームが続きから実行する
            fading = true;
            Debug.Log("[RecollectionUnlock] 明転が終わるまで最初の台詞を待たせます");
        });
        return wait || fading;
    }

    void CancelFirstTalkWait()
    {
        waitFirstTalk = false;
        talkTagHook.Uninstall();
    }

    // --- 終わりの暗転

    // FreeModeMain.ks の *シーン再生_一般 は、会話から戻るとすぐ @FreeRestoreBackupData → @FreeCall を実行する。
    // @FreeCall は一覧の初期化（FreeModeInit.OnCall：背景・カメラ・メイドの位置と姿勢のリセット）を始めるが、
    // 自分では暗転しない。会話が明るいまま終わると、初期化の途中（メイドの読み込み待ちの間）が見えてしまう。
    // 会話の最後（@return）と @FreeCall の間にある @FreeRestoreBackupData に割り込み、暗転が終わるまで KAG を待たせる。
    // この命令は会話が終わったあとにしか実行されないので、会話の途中で暗転することはない。
    // 命令の登録はシーンが終わるとゲームが消す（SceneFreeModeSelectManager.OnDestroy）ので、シーンごとに差し替え、
    // こちらで戻す必要はない。途中でほかの MOD に元の処理を書き戻されていないかは、再生の開始ごとに確かめる。
    void HookRestoreTag()
    {
        var sm = GameMain.Instance.ScriptMgr;
        if (sm == null || sm.adv_kag == null || sm.adv_kag.kag == null) return;  // 次のフレームで試す
        restoreTagHookTried = true;
        restoreTagHook.Install(sm.adv_kag.kag);
    }

    void RecheckRestoreHook()
    {
        if (restoreTagHookTried) Guard("会話の終わりの割り込みの確認", HookRestoreTag);
    }

    // @FreeRestoreBackupData の代わりに呼ばれる（会話が終わった直後）。戻り値は「待ちに入るか」
    bool OnFreeRestoreTag(KagTagSupport tag_data)
    {
        string file = talkFile;
        talkFile = null;

        // 元の処理は、メイドのフラグ・関係・性癖などのデータを会話の前の値に戻す。見た目は変わらないので先に呼ぶ
        // （暗転の完了を待って呼ぶと、暗転が途切れたときに呼び損ねるおそれがある）
        bool wait = restoreTagHook.Original(tag_data);

        if (file == null) return wait;  // 追加した項目の会話ではない
        bool fading = false;
        if (!Guard("会話の終わりの暗転", () => fading = FadeOutAtTalkEnd())) return wait;
        return wait || fading;
    }

    // 本編の呼び出し元（nom_main_0001.ks）が会話から戻った直後に実行する @fade out black time=500 sync と
    // 同じ処理（ADVKagManager.TagFade）。一覧の画面が必ず明転する（COM の性格の会話も暗転したまま一覧へ戻る）
    bool FadeOutAtTalkEnd()
    {
        var sm  = GameMain.Instance.ScriptMgr;
        var cam = GameMain.Instance.MainCamera;
        // 会話が自分で暗転して終わったか（COM の性格の会話）は、画面の状態で見分ける。暗転の途中なら FadeOut は何もせず、
        // 終わるのを待つだけになる。明転の途中なら、明転を終わらせてから暗転する
        var state = cam.GetFadeState();
        if (state == CameraMain.FadeState.Out) return false;  // もう暗い
        sm.adv_kag.MessageWindowMgr.ClearText();
        sm.is_motion_blend = false;
        cam.FadeOut(0.5f, false, null, true, Color.black);
        sm.adv_kag.SetFadeWait(true);  // 暗転が終わると、ゲームが次の命令（@FreeCall）から続ける
        Debug.Log(state == CameraMain.FadeState.ProcOut
            ? "[RecollectionUnlock] 会話が暗転の途中で終わったため、暗転が終わるまで待ちます"
            : "[RecollectionUnlock] 会話が明るいまま終わったため、一覧へ戻る前に暗転します（画面の状態: " + state + "）");
        return true;
    }

    // --- 再生の開始・終了

    // 失敗したら false（呼び出し元は、劇場の背景の用意へ進む）
    bool TryStartSession(string file, Place place, bool beforePrelude)
    {
        return Guard("再生の開始の記録", () => StartSession(file, place, beforePrelude));
    }

    // beforePrelude: 会話ファイルの最初の命令より前か（シナリオ読み込みの通知から呼ばれたとき true）
    void StartSession(string file, Place place, bool beforePrelude)
    {
        // 会話の中で好感度が上がるため、全メイドの好感度を記録しておき、終わったら戻す
        likabilityBackup.Clear();
        var cm = GameMain.Instance.CharacterMgr;
        for (int i = 0; i < cm.GetStockMaidCount(); i++)
        {
            var maid = cm.GetStockMaid(i);
            if (maid == null || maid.status == null) continue;
            likabilityBackup[maid.status.guid] = maid.status.likability;
        }
        // 会話の中で TmpFlag（無垢飲み35 など。続きの会話の分岐に使われる）が変わるため、これも戻す。
        // TmpFlag はセーブのロード時まで残り、本編の続きの会話に影響するため
        var tmp = GameMain.Instance.CMSystem.m_GenericTmpFlag;
        tmpFlagBackup = tmp == null ? null : new Dictionary<string, int>(tmp);

        sessionActive = true;
        pendingBgm    = PlaceBgm(place);
        bgmAt         = Time.realtimeSinceStartup + 0.3f;
        Debug.Log("[RecollectionUnlock] 飲み会話の回想を開始: " + file + " (" + PlaceName(place) + ")"
                  + (beforePrelude ? "（シナリオ読み込みの通知）" : "（実行ファイルの監視）"));
    }

    // 背景を自分で用意しない劇場の会話なら、劇場の背景を用意する（1回の再生につき1回）。
    // 会話の途中で function.ks などを呼んで戻ったときに、通知や監視でもう一度用意しないよう theaterPreparedFor で防ぐ。
    // theaterPreparedFor は FreeModeMain.ks に戻ったとき（通知・監視・監視が止まっているときは10フレームに1回の軽い確認）と、
    // シーンが変わったときに消す
    void PrepareTheater(string file, bool beforePrelude)
    {
        Prelude prelude;
        if (!theaterFiles.TryGetValue(file, out prelude)) return;
        if (theaterPreparedFor == file) return;
        theaterPreparedFor = file;
        Guard("劇場の背景の用意", () => SetupTheater(prelude, beforePrelude));
    }

    // 劇場の背景を用意する（本編の nom_main_0001.ks の劇場、前の版の呼び出し用 .ks と同じ内容）：
    //   @fade out black time=0 sync / @call file="place" label="*飲み＿劇場" / @MotionScript … / @face … /
    //   @EyeToCamera … / @fade in black time=500 sync
    // place の中の命令だけを、ゲームが C# から KAG の命令を同期で実行するのに使う ScriptManager.tmp_kag で実行する
    // （プライベートモードのロケーションの用意と同じ使い方）。モーション・表情・目線（日本語の引数を含む）と
    // @fade（ADV 専用の命令）は、それぞれに相当する処理を C# で行う。
    void SetupTheater(Prelude prelude, bool beforePrelude)
    {
        var sm = GameMain.Instance.ScriptMgr;
        var cam = GameMain.Instance.MainCamera;
        if (sm == null || cam == null) throw new Exception("ScriptMgr か MainCamera がありません");
        var tmpKag = sm.tmp_kag;  // 無い場合は place の命令だけ飛ばし、ほかと明転は行う

        // 会話ファイルの最初の命令より後で用意する場合（通知が来なかった場合）は、会話ファイルが自分で設定した
        // モーション・表情・目線を上書きしない（前なら、呼び出し用 .ks と同じく設定しておき、会話ファイルが上書きする）
        bool motion = beforePrelude || !prelude.motion;
        bool face   = beforePrelude || !prelude.face;
        bool eye    = beforePrelude || !prelude.eye;
        // 会話ファイルが自分でフェードする場合（c1_nom_0023：冒頭で暗転し、設定してから明転する）は、
        // こちらでは暗転・明転しない（明転した直後に会話ファイルが暗転し、一瞬見えてしまうのを避ける）
        bool fade   = !prelude.fade;

        bool prevBlend = sm.is_motion_blend;
        bool prevEnabled = tmpKag != null && tmpKag.enabled;
        bool placeDone = false;
        try
        {
            // @fade out black time=0 sync に相当（ADVKagManager.TagFade）。会話の開始時は通常もう暗転している。
            // TagFade はメッセージの文字も消すが、あとで見つけた場合は最初の台詞がもう出ているので、消さない
            if (fade)
            {
                if (beforePrelude) sm.adv_kag.MessageWindowMgr.ClearText();
                cam.FadeOut(0f, false, null, true, Color.black);
            }
            sm.is_motion_blend = false;

            // place.ks の *飲み＿劇場（ASCII の命令だけ）を tmp_kag で実行する。前の利用者の待ちが残っていると
            // Exec が何もしないので、待ち（時間などの待ちとフェードの待ち）を消してから実行する
            if (tmpKag != null && tmpKag.kag != null)
            {
                if (prevEnabled)
                    Debug.LogWarning("[RecollectionUnlock] tmp_kag がほかの処理で使用中のため、その待ちと内容を置き換えます");
                tmpKag.SetExecWait(0, false);
                tmpKag.SetFadeWait(false);
                tmpKag.kag.LoadScenarioString(theaterPlaceScript + "@s\n");
                tmpKag.enabled = true;
                tmpKag.Exec();
                tmpKag.enabled = prevEnabled;
                placeDone = true;
            }
            else
            {
                Debug.LogWarning("[RecollectionUnlock] tmp_kag が無いため、劇場の背景（place）を用意できません");
            }

            Maid maid = GameMain.Instance.CharacterMgr.GetMaid(0);
            if (motion)
            {
                // BaseKagManager.TagMotionScript（maid 指定なし・wait なし）に相当する。時間差の予約（wait 指定）の
                // 取り消しと、装備の読み込み待ちは、ここでは要らないので行わない
                LoadTheaterMotion(sm);
                if (sm.is_motion_all_prop_seq && sm.motion_all_prop_seq_maid != null)
                {
                    sm.motion_all_prop_seq_maid.AllProcPropSeqStart();
                    sm.motion_all_prop_seq_maid = null;
                    sm.is_motion_all_prop_seq = false;
                }
            }
            if (face && maid != null) maid.FaceAnime(TheaterFaceName);                      // TagFace に相当
            if (eye && maid != null) maid.EyeToCamera(Maid.EyeMoveType.顔を向ける, 0.5f);     // TagEyeToCamera に相当
        }
        finally
        {
            if (tmpKag != null) tmpKag.enabled = prevEnabled;
            // @fade in black time=500 sync に相当（待ちは最初の @talk で行う。TagFade はここでも文字を消すが、暗転時に
            // 消してあるか、出ている台詞を残したいかのどちらかなので、消さない）。途中で失敗しても、暗転したまま
            // 入力できなくならないよう必ず明転する
            if (fade)
            {
                sm.is_motion_blend = true;
                cam.FadeIn(0.5f, false, null, true, true, Color.black);
            }
            else
            {
                sm.is_motion_blend = prevBlend;
            }
        }
        // 会話ファイルの1行目より前に用意できたときだけ、最初の台詞を明転の終わりまで待たせる
        // （あとで見つけた場合は、最初の台詞がもう出ている）
        if (fade && beforePrelude)
            Guard("最初の台詞の待ちの準備", () => { talkTagHook.Install(sm.adv_kag.kag); waitFirstTalk = true; });
        Debug.Log("[RecollectionUnlock] 劇場の背景を用意しました" + (placeDone ? "" : "（place なし）")
                  + (beforePrelude ? "" : "（会話ファイルの命令のあと。モーション=" + motion + " 表情=" + face
                                          + " 目線=" + eye + " フェード=" + fade + "）"));
    }

    // ScriptManager.LoadMotionScript は COM3D2.5 で末尾に省略可能な引数が増えていて、直接呼ぶと片方のゲームでしか動かない。
    // 実行時に探して呼び、9個目以降（どちらも既定値 false の bool）は false で埋める
    static void LoadTheaterMotion(ScriptManager sm)
    {
        var method = typeof(ScriptManager).GetMethod("LoadMotionScript");
        if (method == null) throw new Exception("ScriptManager.LoadMotionScript がありません");
        var head = new object[] { 0, false, TheaterMotionFile, TheaterMotionLabel, string.Empty, string.Empty, false, true };
        var args = new object[method.GetParameters().Length];
        for (int i = 0; i < args.Length; i++) args[i] = i < head.Length ? head[i] : false;
        method.Invoke(sm, args);
    }

    void EndSession()
    {
        sessionActive = false;
        pendingBgm    = null;
        Guard("好感度の巻き戻し", RestoreLikability);
        Guard("TmpFlag の巻き戻し", RestoreTmpFlags);
        likabilityBackup.Clear();
        tmpFlagBackup = null;
        Debug.Log("[RecollectionUnlock] 飲み会話の回想を終了");
    }

    void RestoreLikability()
    {
        var cm = GameMain.Instance.CharacterMgr;
        int restored = 0;
        for (int i = 0; i < cm.GetStockMaidCount(); i++)
        {
            var maid = cm.GetStockMaid(i);
            if (maid == null || maid.status == null) continue;
            int value;
            if (!likabilityBackup.TryGetValue(maid.status.guid, out value)) continue;
            if (maid.status.likability == value) continue;
            maid.status.likability = value;
            restored++;
        }
        Debug.Log("[RecollectionUnlock] 好感度を戻したメイド: " + restored + " 人");
    }

    void RestoreTmpFlags()
    {
        var tmp = GameMain.Instance.CMSystem.m_GenericTmpFlag;
        if (tmp == null || tmpFlagBackup == null) return;

        // 会話の間に変わったフラグを、戻す前に集める（実機で、戻したことをログだけで確かめられるように）
        var changes = new List<string>();
        foreach (var kv in tmp)
        {
            int before;
            if (!tmpFlagBackup.TryGetValue(kv.Key, out before))
            {
                // 未設定のフラグは、ゲームでは 0 と読まれる（0 を入れただけなら変化なしとして扱う）
                if (kv.Value != 0) changes.Add(kv.Key + " " + kv.Value + " → 0（未設定）");
            }
            else if (before != kv.Value)
                changes.Add(kv.Key + " " + kv.Value + " → " + before);
        }
        foreach (var kv in tmpFlagBackup)
            if (!tmp.ContainsKey(kv.Key)) changes.Add(kv.Key + " 未設定 → " + kv.Value);

        tmp.Clear();
        foreach (var kv in tmpFlagBackup) tmp[kv.Key] = kv.Value;
        Debug.Log(changes.Count == 0
            ? "[RecollectionUnlock] 一時フラグの変化はありませんでした"
            : "[RecollectionUnlock] 一時フラグを戻しました: " + string.Join(" / ", changes.ToArray()));
    }

    // --- 一覧への追加

    void TryInject()
    {
        var fs = GameUty.FileSystem;
        if (fs == null || !fs.IsExistentFile("recollection_normal2.nei")) return;  // まだ準備ができていない
        injected = true;  // 失敗しても毎回やり直さない（ログは Guard が出す）

        var tEveryday = typeof(FreeModeItemEveryday);
        const BindingFlags SF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        const BindingFlags IF = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        // 公式の一覧を先に作らせる（作成済みなら何もしない）。まだ作れないなら、次のシーンでやり直す
        var createCsv = tEveryday.GetMethod("CreateCsvData", SF, null,
            new Type[] { typeof(FreeModeItemEveryday.ScnearioType) }, null);
        var fDataDic = tEveryday.GetField("DataDic", SF);
        var tData    = tEveryday.GetNestedType("EverydayEventData", BindingFlags.NonPublic | BindingFlags.Public);
        if (createCsv == null || fDataDic == null || tData == null)
            throw new Exception("FreeModeItemEveryday の内部構造が想定と異なります");
        if (!CreateOfficialList(createCsv, fDataDic))
        {
            injected = false;
            return;
        }

        // パッチャー（回想の解禁パッチ）が適用されていない環境では、選べない項目になるため追加しない
        if (!IsEverydayUnlockPatched())
        {
            Debug.Log("[RecollectionUnlock] 回想の解禁パッチ（FreeModeItemEveryday::IsEnabledFlag）が適用されていないため、" +
                      "飲み会話の回想項目を追加しません（COM3D2.RecollectionUnlock.Patcher.dll の配置を確認してください）");
            return;
        }

        var dataDic = fDataDic.GetValue(null) as IDictionary;
        var scnerio = dataDic == null ? null : dataDic[FreeModeItemEveryday.ScnearioType.Nitijyou];
        if (scnerio == null) throw new Exception("回想（一般）の一覧がありません");
        var eventDic = scnerio.GetType().GetField("everyday_event_data_dic_", IF).GetValue(scnerio) as IDictionary;
        if (eventDic == null) throw new Exception("回想（一般）の項目の辞書がありません");

        var fId        = tData.GetField("id", IF);
        var fName      = tData.GetField("name", IF);
        var fCall      = tData.GetField("call_file_name", IF);
        var fFlag      = tData.GetField("check_flag_name", IF);
        var fInfo      = tData.GetField("info_text", IF);
        var fNtr       = tData.GetField("netorare", IF);
        var fSub       = tData.GetField("subHerionID", IF);
        var fCond      = tData.GetField("condition_texts", IF);
        var fPersonals = tData.GetField("personalIdList", IF);
        var fGameMode  = tData.GetField("gameMode", IF);

        var personals = MaidStatus.Personal.GetAllDatas(true);  // 所持している性格だけ
        var defs = BuildDefs();
        if (defs.Count > IdPerPersonal) throw new Exception("項目の定義が多すぎます（ID が重なります）");

        // 劇場の背景の用意に使う place.ks の *飲み＿劇場 を読む（読めなければ同じ内容の固定の命令を使う）
        theaterPlaceScript = ReadTheaterPlaceScript(fs);

        int added = 0;
        var skipped = new List<string>();  // 背景を用意できない（劇場以外で背景を用意しない）ため追加しなかった会話

        // 項目は性格ごとに作る（公式の警戒の項目「無垢-警戒-会話イベント in レストラン」と同じ形）
        foreach (var p in personals)
        {
            if (p == null || string.IsNullOrEmpty(p.replaceText)) continue;

            // この性格で再生できる会話を集める（BuildDefs() での位置と、呼び出すファイル）
            var found = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < defs.Count; i++)
            {
                var def = defs[i];
                if (p.oldPersonal != def.legacy) continue;

                string target = p.replaceText + "_NOM_" + def.number;
                if (!fs.IsExistentFile(target + ".ks")) continue;

                byte[] bytes = ReadAllBytes(fs, target + ".ks");
                if (bytes == null) continue;  // 読めない
                Prelude prelude = ScanPrelude(bytes);
                if (!prelude.background && def.place != Place.Theater)
                {
                    // 劇場以外で背景を用意しない会話は想定外（未知の DLC など）。背景を用意できないので追加しない
                    skipped.Add(target);
                    continue;
                }
                // 会話ファイルを直接呼ぶ。背景を用意しない劇場の会話は、再生の開始時にプラグインが劇場の背景を用意する
                found.Add(new KeyValuePair<int, string>(i, "?_NOM_" + def.number));
                playFiles[target.ToLowerInvariant()] = def.place;
                if (!prelude.background) theaterFiles[target.ToLowerInvariant()] = prelude;
            }

            // 同じ場所・関係に複数あるものだけ、末尾に「・１」「・２」…を付けて区別する
            var groupCount = new Dictionary<string, int>();
            foreach (var f in found)
            {
                string key = GroupKey(defs[f.Key]);
                int c;
                groupCount.TryGetValue(key, out c);
                groupCount[key] = c + 1;
            }
            var groupIndex = new Dictionary<string, int>();

            string label = PersonalLabel(p);
            var itemLog = new System.Text.StringBuilder();
            string[] cond = new string[] { label + "タイプとの会話イベントで発生します" };

            foreach (var f in found)
            {
                var def = defs[f.Key];
                string key = GroupKey(def);
                int index;
                groupIndex.TryGetValue(key, out index);
                groupIndex[key] = ++index;
                string suffix = groupCount[key] > 1 ? "・" + ToFullWidthDigits(index) : "";

                int id = IdBase + p.id * IdPerPersonal + f.Key;
                if (eventDic.Contains(id)) { Debug.LogWarning("[RecollectionUnlock] ID が重複しています: " + id); continue; }

                string title = label + "-" + def.relation + "-会話イベント in " + PlaceName(def.place) + suffix;
                string info  = def.relation + "状態の" + label + "タイプ会話イベント。"
                             + PlaceName(def.place) + "でメイドと会話します。";

                object data = Activator.CreateInstance(tData, true);
                fId.SetValue(data, id);
                fName.SetValue(data, title);
                fCall.SetValue(data, f.Value);
                fFlag.SetValue(data, "RecollectionUnlock_NOM_" + id);
                fInfo.SetValue(data, info);
                fNtr.SetValue(data, false);
                fSub.SetValue(data, -1);  // サブヒロインには出さない
                fCond.SetValue(data, cond);
                fPersonals.SetValue(data, new List<int> { p.id });
                fGameMode.SetValue(data, Enum.ToObject(fGameMode.FieldType, 1));  // COM3D（旧作モードでは出さない）
                eventDic.Add(id, data);
                // 不具合報告や実機確認で、項目と呼び出すファイルを対応づけられるようにする（性格ごとに 1 回のログにまとめる）
                string targetName = p.replaceText + "_NOM_" + def.number;
                itemLog.Append("\n  ").Append(id).Append(' ').Append(title).Append(" → ").Append(f.Value)
                       .Append("（").Append(targetName)
                       .Append(theaterFiles.ContainsKey(targetName.ToLowerInvariant()) ? "、劇場の背景をプラグインが用意" : "")
                       .Append("）");
                added++;
            }
            if (itemLog.Length > 0)
                Debug.Log("[RecollectionUnlock] 飲み会話の回想項目（" + label + "）:" + itemLog);
        }
        Debug.Log("[RecollectionUnlock] 飲み会話の回想項目を追加: " + added + " 件");
        if (skipped.Count > 0)
            Debug.LogWarning("[RecollectionUnlock] 背景を用意しない劇場以外の会話のため追加しなかった: "
                             + string.Join(", ", skipped.ToArray()));
    }

    // 公式の一覧（一般）をゲームに作らせる。できたら true。
    // ゲームは一覧を一度しか作らず、途中で例外が出たり、有効な項目の ID の一覧が空だったりすると、空のまま使い続ける。
    // ゲームより先にこちらが作らせて空になった場合は、項目の辞書を null に、閲覧フラグの名前の一覧を空に、こちらが読ませた
    // ID の一覧を null に戻す（あとでゲームかこちらが作り直せるように。入れ物の DataDic[Nitijyou] は残る）。
    // ゲームが先に作った一覧には触らない。
    bool CreateOfficialList(MethodInfo createCsv, FieldInfo fDataDic)
    {
        const BindingFlags SF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        const BindingFlags IF = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        object type = FreeModeItemEveryday.ScnearioType.Nitijyou;

        var dataDic = (IDictionary)fDataDic.GetValue(null);
        object scnerio = dataDic.Contains(type) ? dataDic[type] : null;
        var fItems = fDataDic.FieldType.GetGenericArguments()[1].GetField("everyday_event_data_dic_", IF);
        if (fItems == null) throw new Exception("回想（一般）の項目の辞書がありません");
        if (scnerio != null && fItems.GetValue(scnerio) != null) return true;  // ゲームが作成済み

        // 有効な項目の ID の一覧も、一度読むと（空でも）覚えられる。ほかの回想の一覧（ストーリー・ライフモード）も使うので、
        // こちらが読ませた分は、失敗したら戻す
        var idLists = new FieldInfo[]
        {
            typeof(AbstractFreeModeItem).GetField("enabled_id_list_", SF),
            typeof(AbstractFreeModeItem).GetField("enabledOld_id_list_", SF),
        };
        var resetIdLists = new List<FieldInfo>();
        foreach (var f in idLists)
            if (f != null && f.GetValue(null) == null) resetIdLists.Add(f);

        string problem = null;
        // CM3D2 との連携が有効なら、CM3D2 側の一覧も開く（無いとゲームが終了する作りなので、先に確かめる）
        if (GameUty.IsEnabledCompatibilityMode
            && (GameUty.FileSystemOld == null || !GameUty.FileSystemOld.IsExistentFile("recollection_normal2.nei")))
        {
            problem = "CM3D2 側の recollection_normal2.nei がありません";
        }
        else
        {
            try
            {
                createCsv.Invoke(null, new object[] { type });
                scnerio = dataDic.Contains(type) ? dataDic[type] : null;
                var items = scnerio == null ? null : fItems.GetValue(scnerio) as IDictionary;
                if (items == null || items.Count == 0) problem = "項目が 0 件です";
            }
            catch (Exception e)
            {
                problem = (e is TargetInvocationException && e.InnerException != null ? e.InnerException : e).ToString();
            }
            if (problem == null) return true;

            scnerio = dataDic.Contains(type) ? dataDic[type] : null;
            if (scnerio != null)
            {
                fItems.SetValue(scnerio, null);
                var fFlags = scnerio.GetType().GetField("flag_name_set_", IF);
                var flags = fFlags == null ? null : fFlags.GetValue(scnerio) as HashSet<string>;
                if (flags != null) flags.Clear();
            }
            foreach (var f in resetIdLists) f.SetValue(null, null);
        }

        if (!listNotReadyLogged)
            Debug.LogWarning("[RecollectionUnlock] 公式の回想の一覧をまだ作れないため、飲み会話の項目の追加を次のシーンでやり直します: " + problem);
        listNotReadyLogged = true;
        return false;
    }

    static string GroupKey(Def def)
    {
        return ((int)def.place).ToString() + "|" + def.relation;
    }

    // 1 → "１"、12 → "１２"（公式の項目名「あの子とナイトプールデート・１」に合わせた全角数字）
    static string ToFullWidthDigits(int n)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in n.ToString()) sb.Append((char)('０' + (c - '0')));
        return sb.ToString();
    }

    // FreeModeItemEveryday.IsEnabledFlag がパッチャーで「常に true」に書き換えられているか。
    // パッチが無いと、追加した項目は閲覧フラグが無いので選べない。パッチャー DLL を外した環境で
    // 選べない項目が一覧に残らないよう、パッチが実際に適用されている場合だけ項目を足す。
    // どこにも立たないフラグ名で呼び、true が返ればパッチ済み（パッチ前の処理はプレイヤーのフラグを読むだけで、何も書かない）。
    // パッチャーの型は参照しない（パッチャー DLL が無くても型の読み込みエラーにならないように）。
    static bool IsEverydayUnlockPatched()
    {
        try
        {
            return FreeModeItemEveryday.IsEnabledFlag(FreeModeItemEveryday.ScnearioType.Nitijyou, ProbeFlagName);
        }
        catch (Exception e)
        {
            // パッチ前の処理が失敗した（プレイヤーの状態が未作成など）。パッチ済みなら例外は出ないので、未適用とみなす
            Debug.Log("[RecollectionUnlock] 回想の解禁パッチの確認で例外（未適用とみなす）: " + e.Message);
            return false;
        }
    }

    // 会話ファイルの最初の台詞（@talk）より前にある命令
    public class Prelude
    {
        public bool background;  // 背景を用意する（@call file="place…" か @SetBg）
        public bool motion;      // @MotionScript
        public bool face;        // @face（@FaceBlend などは含まない）
        public bool eye;         // @EyeToCamera
        public bool fade;        // @fade
    }

    // 背景の用意は @call file="place" / @call file="place_bg" / @SetBg のいずれか（@if の中で字下げされることもある）。
    // スクリプトは CP932 だが、調べる命令はすべて ASCII なので、行頭（空白を飛ばした位置）をバイト列のまま比べる
    // （改行 0x0A・タブ・空白の直後は 2 バイト文字の途中にならない）。
    static readonly byte[] PatTalk      = System.Text.Encoding.ASCII.GetBytes("@talk");
    static readonly byte[] PatCallPlace = System.Text.Encoding.ASCII.GetBytes("@call file=\"place");
    static readonly byte[] PatSetBg     = System.Text.Encoding.ASCII.GetBytes("@setbg");
    static readonly byte[] PatMotion    = System.Text.Encoding.ASCII.GetBytes("@motionscript");
    static readonly byte[] PatFace      = System.Text.Encoding.ASCII.GetBytes("@face");
    static readonly byte[] PatEye       = System.Text.Encoding.ASCII.GetBytes("@eyetocamera");
    static readonly byte[] PatFade      = System.Text.Encoding.ASCII.GetBytes("@fade");

    static byte[] ReadAllBytes(AFileSystemBase fs, string file)
    {
        using (var f = fs.FileOpen(file))
        {
            if (f == null || !f.IsValid()) return null;
            return f.ReadAll();
        }
    }

    public static Prelude ScanPrelude(byte[] bytes)
    {
        var r = new Prelude();
        if (bytes == null) return r;
        int pos = 0;
        while (pos < bytes.Length)
        {
            // 行頭の空白・タブを飛ばす
            int i = pos;
            while (i < bytes.Length && (bytes[i] == (byte)' ' || bytes[i] == (byte)'\t')) i++;
            if (StartsWithTag(bytes, i, PatTalk)) break;
            if (StartsWithIgnoreCase(bytes, i, PatCallPlace) || StartsWithTag(bytes, i, PatSetBg)) r.background = true;
            if (StartsWithTag(bytes, i, PatMotion)) r.motion = true;
            if (StartsWithTag(bytes, i, PatFace))   r.face   = true;
            if (StartsWithTag(bytes, i, PatEye))    r.eye    = true;
            if (StartsWithTag(bytes, i, PatFade))   r.fade   = true;
            // 次の行へ
            while (i < bytes.Length && bytes[i] != (byte)'\n') i++;
            pos = i + 1;
        }
        return r;
    }

    // 命令名が一致し、その後ろが空白・改行・行末（@face と @FaceBlend を区別する）
    static bool StartsWithTag(byte[] data, int start, byte[] pat)
    {
        if (!StartsWithIgnoreCase(data, start, pat)) return false;
        int end = start + pat.Length;
        if (end >= data.Length) return true;
        byte c = data[end];
        return c == (byte)' ' || c == (byte)'\t' || c == (byte)'\r' || c == (byte)'\n';
    }

    // place.ks の *飲み＿劇場 の命令を取り出す。決めた命令（TheaterPlaceTags）だけの ASCII の行で、
    // 次の @return までに収まっていれば使う。想定と違えば（@return より先に次のラベルが来た場合を含む）
    // 固定の内容（TheaterPlaceFallback）を使う
    static string ReadTheaterPlaceScript(AFileSystemBase fs)
    {
        string result = null;
        try
        {
            byte[] bytes = ReadAllBytes(fs, "place.ks");
            if (bytes != null) result = ExtractTheaterPlaceScript(bytes);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[RecollectionUnlock] place.ks の読み込み失敗: " + e.Message);
        }
        if (result == null)
        {
            Debug.LogWarning("[RecollectionUnlock] place.ks の *飲み＿劇場 を想定どおりに読めないため、固定の内容で劇場の背景を用意します");
            return TheaterPlaceFallback;
        }
        Debug.Log("[RecollectionUnlock] 劇場の背景の命令（place.ks の *飲み＿劇場）:\n" + result);
        return result;
    }

    public static string ExtractTheaterPlaceScript(byte[] bytes)
    {
        // ラベルの行を探す
        int pos = 0, start = -1;
        while (pos < bytes.Length)
        {
            int end = pos;
            while (end < bytes.Length && bytes[end] != (byte)'\n') end++;
            int len = end - pos;
            while (len > 0 && (bytes[pos + len - 1] == (byte)'\r' || bytes[pos + len - 1] == (byte)' '
                               || bytes[pos + len - 1] == (byte)'\t')) len--;
            if (len == TheaterLabelCp932.Length && BytesEqual(bytes, pos, TheaterLabelCp932)) { start = end + 1; break; }
            pos = end + 1;
        }
        if (start < 0) return null;

        var sb = new System.Text.StringBuilder();
        bool setBg = false;
        pos = start;
        while (pos < bytes.Length)
        {
            int end = pos;
            while (end < bytes.Length && bytes[end] != (byte)'\n') end++;
            // 行を ASCII として取り出す（ASCII 以外を含む行は、コメントでなければ想定外）
            int a = pos, b = end;
            while (a < b && (bytes[a] == (byte)' ' || bytes[a] == (byte)'\t')) a++;
            while (b > a && (bytes[b - 1] == (byte)'\r' || bytes[b - 1] == (byte)' ' || bytes[b - 1] == (byte)'\t')) b--;
            pos = end + 1;
            if (a == b || bytes[a] == (byte)';') continue;  // 空行・コメント
            if (bytes[a] == (byte)'*') return null;          // @return より先に次のラベル
            for (int k = a; k < b; k++) if (bytes[k] >= 0x80) return null;
            string line = System.Text.Encoding.ASCII.GetString(bytes, a, b - a);
            if (!line.StartsWith("@")) return null;
            string tag = line.Substring(1).Split(' ', '\t')[0].ToLowerInvariant();
            if (tag == "return") return setBg ? sb.ToString() : null;
            if (Array.IndexOf(TheaterPlaceTags, tag) < 0) return null;
            if (tag == "setbg") setBg = true;
            sb.Append(line).Append('\n');
        }
        return null;
    }

    static bool BytesEqual(byte[] data, int start, byte[] pat)
    {
        if (start + pat.Length > data.Length) return false;
        for (int j = 0; j < pat.Length; j++) if (data[start + j] != pat[j]) return false;
        return true;
    }

    // ASCII の英字は大文字・小文字を区別せずに比べる
    static bool StartsWithIgnoreCase(byte[] data, int start, byte[] pat)
    {
        if (start + pat.Length > data.Length) return false;
        for (int j = 0; j < pat.Length; j++)
        {
            byte b = data[start + j];
            if (b >= (byte)'A' && b <= (byte)'Z') b = (byte)(b + 32);
            byte p = pat[j];
            if (p >= (byte)'A' && p <= (byte)'Z') p = (byte)(p + 32);
            if (b != p) return false;
        }
        return true;
    }

    // 例外をログに出して握りつぶす。成功したら true
    static bool Guard(string name, Action action)
    {
        try { action(); return true; }
        catch (Exception e)
        {
            Debug.LogError("[RecollectionUnlock] " + name + " 失敗: " + e);
            return false;
        }
    }
}
