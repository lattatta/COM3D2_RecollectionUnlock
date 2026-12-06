using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityInjector;
using UnityInjector.Attributes;
using COM3D2.RecollectionUnlock.Patcher;

[PluginName("RecollectionUnlock Plugin")]
[PluginVersion("1.2.2")]
public class RecollectionUnlockPlugin : PluginBase
{
    // --- リフレクション（スキル用）

    private static readonly FieldInfo s_enabledSkillIds = GetStaticField(
        typeof(Yotogis.Skill), "enabledSkillIds");

    private static readonly MethodInfo s_skillGet = GetStaticMethod(
        typeof(Yotogis.Skill), "Get", new System.Type[] { typeof(int) });

    private static readonly FieldInfo s_startCallFile2 = GetField_StartCallFile2();
    private static readonly FieldInfo s_replaceText     = GetField_ReplaceText();

    // --- リフレクション（性癖用）

    private static readonly MethodInfo    s_addPropensity   = GetStatusMethod("AddPropensity");
    private static readonly MethodInfo    s_removeProp      = GetStatusMethod("RemovePropensity");
    private static readonly PropertyInfo  s_propensitysProp = GetStatusProp("propensitys");
    private static readonly int[]         s_allPropIds      = FindAllPropensityIds();

    // --- 静的ヘルパー（スキル用）

    static FieldInfo GetStaticField(System.Type t, string name)
    {
        if (object.ReferenceEquals(t, null)) return null;
        return t.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
    }
    static MethodInfo GetStaticMethod(System.Type t, string name, System.Type[] args)
    {
        if (object.ReferenceEquals(t, null)) return null;
        return t.GetMethod(name,
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public,
            null, args, null);
    }
    static FieldInfo GetField_StartCallFile2()
    {
        var dt = typeof(Yotogis.Skill).GetNestedType("Data",
            BindingFlags.Public | BindingFlags.NonPublic);
        if (object.ReferenceEquals(dt, null)) return null;
        return dt.GetField("start_call_file2",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    }
    static FieldInfo GetField_ReplaceText()
    {
        var dt = typeof(MaidStatus.Personal).GetNestedType("Data",
            BindingFlags.Public | BindingFlags.NonPublic);
        if (object.ReferenceEquals(dt, null)) return null;
        return dt.GetField("replaceText",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    }

    // --- 静的ヘルパー（性癖用）

    static System.Type GetStatusType()
    {
        var prop = typeof(Maid).GetProperty("status",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (object.ReferenceEquals(prop, null)) return null;
        return prop.PropertyType;
    }
    static MethodInfo GetStatusMethod(string name)
    {
        var t = GetStatusType();
        if (object.ReferenceEquals(t, null)) return null;
        foreach (var m in t.GetMethods(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            if (m.Name == name && m.GetParameters().Length == 1)
                return m;
        return null;
    }
    static PropertyInfo GetStatusProp(string name)
    {
        var t = GetStatusType();
        if (object.ReferenceEquals(t, null)) return null;
        return t.GetProperty(name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    }

    static HashSet<int> ReadPropensityIds(object statusObj)
    {
        var result = new HashSet<int>();
        if (object.ReferenceEquals(s_propensitysProp, null)) return result;
        var dict = s_propensitysProp.GetValue(statusObj, null);
        if (object.ReferenceEquals(dict, null)) return result;
        var idict = dict as System.Collections.IDictionary;
        if (!object.ReferenceEquals(idict, null))
        {
            foreach (object key in idict.Keys)
                try { result.Add((int)key); } catch { }
            return result;
        }
        var keysProp = dict.GetType().GetProperty("Keys",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (!object.ReferenceEquals(keysProp, null))
        {
            var keys = keysProp.GetValue(dict, null) as System.Collections.IEnumerable;
            if (!object.ReferenceEquals(keys, null))
                foreach (object key in keys)
                    try { result.Add((int)key); } catch { }
        }
        return result;
    }

    static int[] FindAllPropensityIds()
    {
        var bf = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var targets = new List<System.Type>();
        var statusType = GetStatusType();
        if (!object.ReferenceEquals(statusType, null)) targets.Add(statusType);
        foreach (string typeName in new string[] {
            "MaidStatus.Propensity",
            "MaidStatus.Propensity, Assembly-CSharp" })
        {
            var t = System.Type.GetType(typeName);
            if (!object.ReferenceEquals(t, null)) { targets.Add(t); break; }
        }
        foreach (var target in targets)
        {
            foreach (var nested in target.GetNestedTypes(bf | BindingFlags.Instance))
                foreach (var f in nested.GetFields(bf))
                {
                    var ids = TryExtractIntKeys(f.GetValue(null));
                    if (!object.ReferenceEquals(ids, null) && ids.Length > 0) return ids;
                }
            foreach (var f in target.GetFields(bf))
            {
                var ids = TryExtractIntKeys(f.GetValue(null));
                if (!object.ReferenceEquals(ids, null) && ids.Length > 0) return ids;
            }
        }
        return null;
    }

    static int[] TryExtractIntKeys(object val)
    {
        if (object.ReferenceEquals(val, null)) return null;
        var idict = val as System.Collections.IDictionary;
        if (!object.ReferenceEquals(idict, null) && idict.Count > 0)
        {
            var list = new List<int>();
            foreach (object k in idict.Keys)
                try { list.Add((int)k); } catch { break; }
            if (list.Count > 0) return list.ToArray();
        }
        return null;
    }

    // --- 回想モードフラグ（パッチャー DLL の静的フィールドを直接操作）

    static void SetRecollectionMode(bool value)
    {
        RecollectionUnlockPatcher.IsRecollectionMode = value;
        Debug.Log("[RecollectionUnlock] IsRecollectionMode = " + value);
    }

    // --- セッション管理

    private Dictionary<int, HashSet<int>> originalsByMaid    = new Dictionary<int, HashSet<int>>();
    private Dictionary<int, HashSet<int>> originalPropByMaid = new Dictionary<int, HashSet<int>>();
    private bool   sessionActive         = false;
    private bool   pendingAdd            = false;
    private int    waitFrames            = 0;
    private bool   enteredAsRecollection = false;  // 回想ルートで SceneYotogi に入ったか
    private string prevScene1            = "";
    private string prevScene2            = "";

    // --- Unity ライフサイクル

    public void OnLevelWasLoaded(int level)
    {
        string scene = Application.loadedLevelName;

        if (scene == "SceneYotogi")
        {
            bool isRecollection = (prevScene2 == "SceneFreeModeSelect");
            Debug.Log("[RecollectionUnlock] SceneYotogi: prev2=\"" + prevScene2 +
                      "\" isRecollection=" + isRecollection);

            if (isRecollection)
            {
                enteredAsRecollection = true;
                originalsByMaid.Clear();
                originalPropByMaid.Clear();
                sessionActive = false;
                pendingAdd    = true;
                waitFrames    = 0;
                SetRecollectionMode(true);
            }
        }
        else
        {
            // SceneYotogi から抜けた（または他シーン遷移）
            if (enteredAsRecollection)
            {
                enteredAsRecollection = false;
                if (sessionActive)
                {
                    RemoveAddedSkills();
                    RemoveAddedPropensities();
                }
                sessionActive = false;
                originalsByMaid.Clear();
                originalPropByMaid.Clear();
                SetRecollectionMode(false);  // sessionActive の有無に関わらず必ず解除
            }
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
        TryAddAllSkills();
        TryAddAllPropensities();
    }

    // --- スキル処理

    void TryAddAllSkills()
    {
        if (object.ReferenceEquals(s_enabledSkillIds, null)) return;
        var enabledIds = s_enabledSkillIds.GetValue(null) as HashSet<int>;
        if (object.ReferenceEquals(enabledIds, null) || enabledIds.Count == 0) return;

        var cm = GameMain.Instance.CharacterMgr;
        if (object.ReferenceEquals(cm, null)) return;

        var fs = GameUty.FileSystem;

        for (int i = 0; i < cm.GetMaidCount(); i++)
        {
            var maid = cm.GetMaid(i);
            if (object.ReferenceEquals(maid, null)) continue;

            string replaceText = GetMaidReplaceText(maid);
            var skillSystem = maid.status.yotogiSkill;

            var originals = new HashSet<int>();
            foreach (int id in enabledIds)
                if (skillSystem.Contains(id)) originals.Add(id);
            originalsByMaid[i] = originals;

            foreach (int id in enabledIds)
                if (!skillSystem.Contains(id)
                    && IsSkillAllowedForPersonal(maid, id)
                    && SkillFile2Exists(fs, id, replaceText))
                    skillSystem.Add(id);
        }

        sessionActive = true;
    }

    void RemoveAddedSkills()
    {
        if (object.ReferenceEquals(s_enabledSkillIds, null)) return;
        var enabledIds = s_enabledSkillIds.GetValue(null) as HashSet<int>;
        if (object.ReferenceEquals(enabledIds, null)) return;

        var cm = GameMain.Instance.CharacterMgr;
        if (object.ReferenceEquals(cm, null)) return;

        for (int i = 0; i < cm.GetMaidCount(); i++)
        {
            var maid = cm.GetMaid(i);
            if (object.ReferenceEquals(maid, null)) continue;

            HashSet<int> originals;
            if (!originalsByMaid.TryGetValue(i, out originals)) continue;

            var skillSystem = maid.status.yotogiSkill;
            foreach (int id in enabledIds)
                if (!originals.Contains(id) && skillSystem.Contains(id))
                    skillSystem.Remove(id);
        }
    }

    // --- 性癖処理

    void TryAddAllPropensities()
    {
        if (object.ReferenceEquals(s_addPropensity, null)) return;
        if (object.ReferenceEquals(s_allPropIds, null) || s_allPropIds.Length == 0) return;

        var cm = GameMain.Instance.CharacterMgr;
        if (object.ReferenceEquals(cm, null)) return;

        for (int i = 0; i < cm.GetMaidCount(); i++)
        {
            var maid = cm.GetMaid(i);
            if (object.ReferenceEquals(maid, null)) continue;

            var statusObj = (object)maid.status;
            var originals = ReadPropensityIds(statusObj);
            originalPropByMaid[i] = originals;

            foreach (int id in s_allPropIds)
                if (!originals.Contains(id))
                    try { s_addPropensity.Invoke(statusObj, new object[] { id }); }
                    catch { }
        }
    }

    void RemoveAddedPropensities()
    {
        if (object.ReferenceEquals(s_removeProp, null)) return;
        if (object.ReferenceEquals(s_allPropIds, null)) return;

        var cm = GameMain.Instance.CharacterMgr;
        if (object.ReferenceEquals(cm, null)) return;

        for (int i = 0; i < cm.GetMaidCount(); i++)
        {
            var maid = cm.GetMaid(i);
            if (object.ReferenceEquals(maid, null)) continue;

            HashSet<int> originals;
            if (!originalPropByMaid.TryGetValue(i, out originals)) continue;

            var statusObj = (object)maid.status;
            foreach (int id in s_allPropIds)
                if (!originals.Contains(id))
                    try { s_removeProp.Invoke(statusObj, new object[] { id }); }
                    catch { }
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

    bool SkillFile2Exists(AFileSystemBase fs, int skillId, string replaceText)
    {
        if (object.ReferenceEquals(fs, null)) return true;
        if (object.ReferenceEquals(s_skillGet, null)) return true;
        if (object.ReferenceEquals(s_startCallFile2, null)) return true;

        var skillData = s_skillGet.Invoke(null, new object[] { skillId });
        if (object.ReferenceEquals(skillData, null)) return false;

        var file2 = s_startCallFile2.GetValue(skillData) as string;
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

    string GetMaidReplaceText(Maid maid)
    {
        try
        {
            if (!object.ReferenceEquals(s_replaceText, null))
            {
                var personal = maid.status.personal;
                if (!object.ReferenceEquals(personal, null))
                {
                    var text = s_replaceText.GetValue(personal) as string;
                    if (!string.IsNullOrEmpty(text)) return text;
                }
            }
        }
        catch { }
        return "A1";
    }
}
