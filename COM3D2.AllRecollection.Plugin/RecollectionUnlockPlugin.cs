using System.Collections.Generic;
using UnityEngine;
using UnityInjector;
using UnityInjector.Attributes;
using COM3D2.RecollectionUnlock.Patcher;

[PluginName("RecollectionUnlock Plugin")]
[PluginVersion("1.3.0")]
public class RecollectionUnlockPlugin : PluginBase
{
    const string SceneYotogi    = "SceneYotogi";
    const string SceneYotogiOld = "SceneYotogiOld";  // 互換メイド（CM3D2形式）の夜伽

    private static readonly System.Reflection.FieldInfo s_enabledSkillIds =
        typeof(Yotogis.Skill).GetField("enabledSkillIds",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Public);

    // --- 回想モードフラグ（パッチャー DLL の静的フィールドを直接操作）

    static void SetRecollectionMode(bool value)
    {
        RecollectionUnlockPatcher.IsRecollectionMode = value;
        Debug.Log("[RecollectionUnlock] IsRecollectionMode = " + value);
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

    // --- Unity ライフサイクル

    public void OnLevelWasLoaded(int level)
    {
        string scene = Application.loadedLevelName;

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

        bool ok = RecollectionUnlockPatcher.SaveGuardApplied;
        if (!ok)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(typeof(RecollectionUnlockPatcher).Assembly.Location);
                string path = System.IO.Path.Combine(dir, RecollectionUnlockPatcher.LogFileName);
                if (System.IO.File.Exists(path))
                    foreach (string line in System.IO.File.ReadAllLines(path))
                        if (line.Trim() == RecollectionUnlockPatcher.SaveGuardOkMarker) { ok = true; break; }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[RecollectionUnlock] パッチャーログの確認失敗: " + e.Message);
            }
        }

        if (!ok)
            Debug.LogError("[RecollectionUnlock] セーブ抑制パッチが適用されていないため、スキル・性癖の一時付与を無効にします。" +
                           "Sybaris/RecollectionUnlock.log を確認してください。");
        s_saveGuardApplied = ok;
        return ok;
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
