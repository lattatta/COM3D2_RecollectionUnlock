using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityInjector;
using UnityInjector.Attributes;
using COM3D2.RecollectionUnlock.Patcher;

[PluginName("RecollectionUnlock Plugin")]
[PluginVersion("1.5.0")]
public class RecollectionUnlockPlugin : PluginBase
{
    const string SceneYotogi    = "SceneYotogi";
    const string SceneYotogiOld = "SceneYotogiOld";  // 互換メイド（CM3D2形式）の夜伽

    private static readonly System.Reflection.FieldInfo s_enabledSkillIds =
        typeof(Yotogis.Skill).GetField("enabledSkillIds",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Public);

    // --- 回想モードフラグ（パッチャー DLL の静的フィールドを直接操作）
    // パッチャー DLL が無い環境では、パッチャーの型に触れた時点で型の読み込みエラーになる。
    // 触れるのは NoInlining のメソッドの中だけにし（呼び出し元の JIT で読み込みが起きないように）、呼び出し元で例外を受ける。

    // パッチャーのアセンブリが読み込まれているか（Sybaris か BepInEx が読み込む）。読み込まれていなければ、型に触れずに済ませる。
    // 見つかった結果だけを覚える（パッチャーが後から読み込まれる構成もありうるので、見つからなければ毎回確かめ直す）
    private static bool s_patcherLoaded;
    private static bool s_patcherMissingLogged;
    static bool IsPatcherLoaded()
    {
        if (s_patcherLoaded) return true;
        bool found = false;
        try
        {
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
                if (asm.GetName().Name == "COM3D2.RecollectionUnlock.Patcher") { found = true; break; }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[RecollectionUnlock] 読み込み済みアセンブリの確認失敗: " + e.Message);
        }
        if (!found && !s_patcherMissingLogged)
        {
            Debug.LogWarning("[RecollectionUnlock] パッチャー DLL が読み込まれていません。回想の解禁・セーブ抑制は動きません。");
            s_patcherMissingLogged = true;
        }
        s_patcherLoaded = found;
        return found;
    }

    static void SetRecollectionMode(bool value)
    {
        if (!IsPatcherLoaded()) return;
        try
        {
            SetPatcherRecollectionMode(value);
            Debug.Log("[RecollectionUnlock] IsRecollectionMode = " + value);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[RecollectionUnlock] パッチャーに回想モードを設定できません（パッチャー DLL が無い？）: " + e.Message);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void SetPatcherRecollectionMode(bool value)
    {
        RecollectionUnlockPatcher.IsRecollectionMode = value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool GetPatcherSaveGuardApplied()
    {
        return RecollectionUnlockPatcher.SaveGuardApplied;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string GetPatcherLogPath()
    {
        string dir = System.IO.Path.GetDirectoryName(typeof(RecollectionUnlockPatcher).Assembly.Location);
        return System.IO.Path.Combine(dir, RecollectionUnlockPatcher.LogFileName);
    }

    // --- セッション管理
    // 一時付与したものだけを記録し、退場時にそれだけを外す。
    // キーはメイドの guid（スロット番号だとメイドの入れ替わりで別人のスキルを消してしまうため）。

    private Dictionary<string, List<int>>  addedSkillsByMaid    = new Dictionary<string, List<int>>();
    private Dictionary<string, List<int>>  addedOldSkillsByMaid = new Dictionary<string, List<int>>();
    private Dictionary<string, List<int>>  addedPropByMaid      = new Dictionary<string, List<int>>();
    private bool   pendingAdd            = false;
    private bool   pendingIsOld          = false;
    private int    waitFrames            = 0;
    private bool   enteredAsRecollection = false;  // 回想ルートで夜伽シーンに入ったか
    private string prevScene1            = "";
    private string prevScene2            = "";

    // 飲み会話の回想（一般タブへの項目追加・再生中の BGM と好感度）
    private readonly NomRecollection nomRecollection = new NomRecollection();

    // --- Unity ライフサイクル

    public void Awake()
    {
        // COM3D2.5 の BepInEx.UnityInjectorLoader は、プラグインを載せた GameObject をシーン切り替えから保護しない。
        // 呼ばないと、ロゴ画面を抜けた時点でこのプラグインが破棄される（Sybaris では保護済みで、重ねて呼んでも害は無い）
        DontDestroyOnLoad(gameObject);
    }

    public void OnLevelWasLoaded(int level)
    {
        string scene = Application.loadedLevelName;

        nomRecollection.OnLevelWasLoaded(scene);

        if (scene == SceneYotogi || scene == SceneYotogiOld)
        {
            bool isRecollection = (prevScene2 == "SceneFreeModeSelect");
            Debug.Log("[RecollectionUnlock] " + scene + ": prev2=\"" + prevScene2 +
                      "\" isRecollection=" + isRecollection);

            if (isRecollection)
            {
                // 念のため前回分が残っていれば先に戻す
                RollbackAll();
                enteredAsRecollection = true;
                pendingAdd    = true;
                pendingIsOld  = (scene == SceneYotogiOld);
                waitFrames    = 0;
                SetRecollectionMode(true);
            }
        }
        else if (enteredAsRecollection)
        {
            // 夜伽シーンから抜けた（または他シーン遷移）
            enteredAsRecollection = false;
            pendingAdd = false;
            RollbackAll();
            SetRecollectionMode(false);
        }

        prevScene2 = prevScene1;
        prevScene1 = scene;
    }

    public void Update()
    {
        nomRecollection.Update();

        if (!pendingAdd) return;
        waitFrames++;
        if (waitFrames < 2) return;
        pendingAdd = false;

        // セーブ抑制パッチが無い状態では、一時付与したものがセーブに残る危険があるため付与しない
        if (!IsSaveGuardApplied()) return;

        if (pendingIsOld) Guard("互換スキル付与", TryAddAllOldSkills);
        else              Guard("スキル付与", TryAddAllSkills);
        Guard("性癖付与", TryAddAllPropensities);
    }

    // --- セーブ抑制パッチの適用確認

    private static bool? s_saveGuardApplied;

    // パッチャーの static フラグを優先し、false ならパッチャーが起動時に書いたログの目印で確認する
    // （パッチ時と実行時でパッチャー DLL が別インスタンスとして読まれ、static が共有されない場合の保険）
    static bool IsSaveGuardApplied()
    {
        if (s_saveGuardApplied.HasValue) return s_saveGuardApplied.Value;

        bool ok = false;
        bool readable = IsPatcherLoaded();
        if (readable)
        {
            try
            {
                ok = GetPatcherSaveGuardApplied();
            }
            catch (System.Exception e)
            {
                // パッチャーの型を読めない。ログの目印の確認もできないので未適用とする
                Debug.LogWarning("[RecollectionUnlock] パッチャーの状態を読めません: " + e.Message);
                readable = false;
            }
        }
        if (!readable)
        {
            // パッチャーが後から読み込まれる構成に備え、ここでは結果を覚えない
            Debug.LogError("[RecollectionUnlock] パッチャーの状態を読めないため、スキル・性癖の一時付与を無効にします。");
            return false;
        }
        // ログの目印は前回の起動のものが残っていることがあるので、今回の起動で書かれたログだけを信じる
        bool byLog = false;
        string times;
        bool fresh = IsPatcherLogFromThisRun(out times);
        if (!ok && fresh)
        {
            try
            {
                foreach (string line in System.IO.File.ReadAllLines(GetPatcherLogPath()))
                    if (line.Trim() == RecollectionUnlockPatcher.SaveGuardOkMarker) { ok = byLog = true; break; }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[RecollectionUnlock] パッチャーログの確認失敗: " + e.Message);
            }
        }

        // 結果は覚えるので、このログは1回だけ出る
        Debug.Log("[RecollectionUnlock] セーブ抑制パッチ: " +
                  (ok ? "適用済み（" + (byLog ? "パッチャーログの目印" : "パッチャーのフラグ") + "で確認）" : "未適用") +
                  " / " + times);
        if (!ok)
            Debug.LogError("[RecollectionUnlock] セーブ抑制パッチが適用されていないため、スキル・性癖の一時付与を無効にします。" +
                           "パッチャー DLL と同じフォルダの RecollectionUnlock.log を確認してください。");
        s_saveGuardApplied = ok;
        return ok;
    }

    // パッチャーは起動のたびに（ゲームのプロセスの中で、Assembly-CSharp を読み込むときに）ログを書き直す。
    // ログの更新日時がプロセスの開始以降なら、今回の起動で書かれたもの。times は確認用のログの文
    static bool IsPatcherLogFromThisRun(out string times)
    {
        const string Fmt = "yyyy-MM-dd HH:mm:ss";
        string startText = "不明", logText = "不明";
        bool fresh = false;
        try
        {
            System.DateTime now = System.DateTime.UtcNow;
            System.DateTime start;
            string note = "";
            try
            {
                start = GetProcessStartUtc();
                // 取得に失敗したとき、例外ではなく 1601 年などを返す環境があっても、古いログを信じないように
                if (start > now || start.Year < 2000) throw new System.Exception("開始時刻が正しくありません: " + start);
            }
            catch (System.Exception e)
            {
                // 取れないときは、Unity の起動からの経過時間で求める。パッチは Unity が時間を数え始めるより前に
                // 行われるので、1分の余裕を見る（この推定では、約1分以内に終わった前回の起動のログを信じうる。仕様とする）
                start = now.AddSeconds(-Time.realtimeSinceStartup - 60);
                note  = "（推定。" + e.Message + "）";
            }
            startText = start.ToLocalTime().ToString(Fmt) + note;

            string path = GetPatcherLogPath();
            if (!System.IO.File.Exists(path)) logText = "なし";
            else
            {
                System.DateTime written = System.IO.File.GetLastWriteTimeUtc(path);
                logText = written.ToLocalTime().ToString(Fmt);
                fresh = IsWrittenSince(written, start);
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[RecollectionUnlock] パッチャーログの日時の確認失敗: " + e.Message);
        }
        times = "ログの更新 " + logText + "、ゲームの開始 " + startText + (fresh ? "（今回の起動のログ）" : "（今回の起動のログではない）");
        return fresh;
    }

    // 更新日時の刻みが粗いファイルシステム（FAT は2秒）のために、2秒だけ余裕を見る
    public static bool IsWrittenSince(System.DateTime writtenUtc, System.DateTime startUtc)
    {
        return writtenUtc >= startUtc.AddSeconds(-2);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static System.DateTime GetProcessStartUtc()
    {
        using (var p = System.Diagnostics.Process.GetCurrentProcess())
            return p.StartTime.ToUniversalTime();
    }

    void RollbackAll()
    {
        Guard("スキル巻き戻し", RemoveAddedSkills);
        Guard("性癖巻き戻し", RemoveAddedPropensities);
        addedSkillsByMaid.Clear();
        addedOldSkillsByMaid.Clear();
        addedPropByMaid.Clear();
    }

    static void Guard(string name, System.Action action)
    {
        try { action(); }
        catch (System.Exception e)
        {
            Debug.LogError("[RecollectionUnlock] " + name + " 失敗: " + e);
        }
    }

    // --- 対象メイドの列挙

    // 夜伽に参加しているメイド（アクティブスロット）
    static List<Maid> GetActiveMaids()
    {
        var list = new List<Maid>();
        var cm = GameMain.Instance.CharacterMgr;
        if (object.ReferenceEquals(cm, null)) return list;
        for (int i = 0; i < cm.GetMaidCount(); i++)
        {
            var maid = cm.GetMaid(i);
            if (maid != null && maid.status != null) list.Add(maid);
        }
        return list;
    }

    // guid からメイドを探す（スロットから外れていても見つけられるようストック全体を見る）
    static Maid FindMaidByGuid(string guid)
    {
        var cm = GameMain.Instance.CharacterMgr;
        if (object.ReferenceEquals(cm, null)) return null;
        for (int i = 0; i < cm.GetStockMaidCount(); i++)
        {
            var maid = cm.GetStockMaid(i);
            if (maid != null && maid.status != null && maid.status.guid == guid) return maid;
        }
        return null;
    }

    static List<int> GetOrCreate(Dictionary<string, List<int>> dic, string guid)
    {
        List<int> list;
        if (!dic.TryGetValue(guid, out list))
        {
            list = new List<int>();
            dic[guid] = list;
        }
        return list;
    }

    // --- スキル処理（通常の夜伽）

    void TryAddAllSkills()
    {
        // enabledSkillIds は非公開フィールドのためリフレクションで取得する
        var enabledIds = (s_enabledSkillIds == null ? null : s_enabledSkillIds.GetValue(null)) as HashSet<int>;
        if (enabledIds == null || enabledIds.Count == 0) return;

        var fs = GameUty.FileSystem;
        int total = 0;

        foreach (var maid in GetActiveMaids())
        {
            string replaceText = GetMaidReplaceText(maid);
            var skillSystem = maid.status.yotogiSkill;
            var added = GetOrCreate(addedSkillsByMaid, maid.status.guid);

            foreach (int id in enabledIds)
            {
                // Contains は新旧両方のスキルを見る（同じ ID の互換スキル所持時も追加しない）
                if (skillSystem.Contains(id)) continue;
                if (!IsSkillAllowedForPersonal(maid, id)) continue;
                if (!SkillFile2Exists(fs, id, replaceText)) continue;
                skillSystem.Add(id);
                added.Add(id);
                total++;
            }
        }
        Debug.Log("[RecollectionUnlock] スキル一時追加: " + total + " 件");
    }

    // --- スキル処理（互換メイドの夜伽）

    void TryAddAllOldSkills()
    {
        var lists = Yotogis.Skill.Old.skill_data_list;
        if (lists == null) return;

        // 互換夜伽のスクリプトは互換用ファイルシステムから読まれる
        // （YotogiOldManager.Start が compatibilityMode=true にし、ScriptManager は FileSystemOld を使う）
        var fs = GameUty.FileSystemOld;
        int total = 0;

        foreach (var maid in GetActiveMaids())
        {
            var skillSystem = maid.status.yotogiSkill;
            var added = GetOrCreate(addedOldSkillsByMaid, maid.status.guid);

            foreach (var dic in lists)
            {
                if (dic == null) continue;
                foreach (var kv in dic)
                {
                    var data = kv.Value;
                    if (data == null) continue;
                    // 同じ ID の新スキルを持っている場合も追加しない
                    // （Remove(int) は新旧両方から消すため、巻き戻しで新スキルまで消えるのを防ぐ）
                    if (skillSystem.Contains(data.id)) continue;
                    if (!OldSkillFile2Exists(fs, maid, data)) continue;
                    skillSystem.Add(data);
                    added.Add(data.id);
                    total++;
                }
            }
        }
        Debug.Log("[RecollectionUnlock] 互換スキル一時追加: " + total + " 件");
    }

    void RemoveAddedSkills()
    {
        RemoveSkills(addedSkillsByMaid);
        RemoveSkills(addedOldSkillsByMaid);
    }

    static void RemoveSkills(Dictionary<string, List<int>> addedByMaid)
    {
        foreach (var kv in addedByMaid)
        {
            var maid = FindMaidByGuid(kv.Key);
            if (maid == null) continue;
            var skillSystem = maid.status.yotogiSkill;
            foreach (int id in kv.Value)
                if (skillSystem.Contains(id))
                    skillSystem.Remove(id);
        }
    }

    // --- 性癖処理

    void TryAddAllPropensities()
    {
        // 性癖マスタは初回アクセス時に作られるため、付与のたびに取得する。
        // 引数 true で有効な（DLC 所持済みの）性癖だけを対象にする。
        var allProps = MaidStatus.Propensity.GetAllDatas(true);
        if (allProps == null || allProps.Count == 0) return;

        int total = 0;
        foreach (var maid in GetActiveMaids())
        {
            var status = maid.status;
            var added  = GetOrCreate(addedPropByMaid, status.guid);
            foreach (var prop in allProps)
            {
                if (prop == null || status.propensitys.ContainsKey(prop.id)) continue;
                status.AddPropensity(prop.id);
                added.Add(prop.id);
                total++;
            }
        }
        Debug.Log("[RecollectionUnlock] 性癖一時付与: " + total + " 件");
    }

    void RemoveAddedPropensities()
    {
        foreach (var kv in addedPropByMaid)
        {
            var maid = FindMaidByGuid(kv.Key);
            if (maid == null) continue;
            var status = maid.status;
            foreach (int id in kv.Value)
                if (status.propensitys.ContainsKey(id))
                    status.RemovePropensity(id);
        }
    }

    // --- ユーティリティ

    // メイドの性格で実行可能なスキルかを判定する（ゲーム本来の性格チェック）。
    // 性格ごとに同名・同ファイル名のスキルが存在するため、ファイル存在チェックだけでは
    // 他性格用のスキルを除外できない（Issue #7）。
    static bool IsSkillAllowedForPersonal(Maid maid, int skillId)
    {
        try
        {
            var personal = maid.status.personal;
            if (object.ReferenceEquals(personal, null)) return false;

            var skillData = Yotogis.Skill.Get(skillId);
            if (object.ReferenceEquals(skillData, null)) return false;

            return MaidStatus.PersonalEventBlocker.IsEnabledYotodiSkill(personal, skillId)
                && skillData.IsExecPersonal(personal);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[RecollectionUnlock] 性格チェック失敗 skillId=" + skillId + ": " + e.Message);
            return false;
        }
    }

    static bool SkillFile2Exists(AFileSystemBase fs, int skillId, string replaceText)
    {
        if (object.ReferenceEquals(fs, null)) return true;

        var skillData = Yotogis.Skill.Get(skillId);
        if (object.ReferenceEquals(skillData, null)) return false;

        var file2 = skillData.start_call_file2;
        if (string.IsNullOrEmpty(file2)) return false;

        string resolved = file2
            .Replace("?4", replaceText)
            .Replace("?3", replaceText)
            .Replace("?2", replaceText)
            .Replace("?1", replaceText)
            .Replace("?0", replaceText)
            .Replace("?",  replaceText);

        return fs.IsExistentFile(resolved);
    }

    // 互換スキルの開始スクリプトがメイドの性格で存在するか。
    // ゲーム本体は start_call_file / start_call_file2 のうち空でないものを呼ぶので、
    // 空でないものがすべて存在し、かつ少なくとも1つあることを条件にする。
    static bool OldSkillFile2Exists(AFileSystemBase fs, Maid maid, Yotogis.Skill.Old.Data data)
    {
        if (object.ReferenceEquals(fs, null)) return true;
        int found = 0;
        foreach (var file in new string[] { data.start_call_file, data.start_call_file2 })
        {
            if (string.IsNullOrEmpty(file)) continue;
            if (!ScriptFileExists(fs, maid, file)) return false;
            found++;
        }
        return found > 0;
    }

    // ゲーム本体と同じ ScriptManager.ReplacePersonal で性格置換して存在確認する。
    // 1人版の ReplacePersonal(Maid, string) は ?1〜?4（サブメイドの性格）を含むと配列の範囲外を参照するため、
    // 5人分の配列をメイド本人で埋めて渡す（新夜伽側と同じく本人の性格で代用する）。
    static bool ScriptFileExists(AFileSystemBase fs, Maid maid, string file)
    {
        try
        {
            var maids = new Maid[] { maid, maid, maid, maid, maid };
            string resolved = ScriptManager.ReplacePersonal(maids, file);
            if (string.IsNullOrEmpty(resolved)) return false;
            return fs.IsExistentFile(resolved)
                || (!resolved.EndsWith(".ks") && fs.IsExistentFile(resolved + ".ks"));
        }
        catch
        {
            return false;
        }
    }

    static string GetMaidReplaceText(Maid maid)
    {
        try
        {
            var personal = maid.status.personal;
            if (!object.ReferenceEquals(personal, null) && !string.IsNullOrEmpty(personal.replaceText))
                return personal.replaceText;
        }
        catch { }
        return "A1";
    }
}
