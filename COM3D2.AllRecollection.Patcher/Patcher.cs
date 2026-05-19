using System;
using System.IO;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace COM3D2.RecollectionUnlock.Patcher
{
    public static class RecollectionUnlockPatcher
    {
        public static readonly string[] TargetAssemblyNames = { "Assembly-CSharp.dll" };

        // プラグインが設定するフラグ（回想モード中 = true）
        // Assembly-CSharp のパッチ済みメソッドはここを直接参照する
        public static bool IsRecollectionMode = false;

        public static void Patch(AssemblyDefinition assembly)
        {
            string logPath = Path.Combine(
                Path.GetDirectoryName(typeof(RecollectionUnlockPatcher).Assembly.Location),
                "RecollectionUnlock.log");

            StringBuilder log = new StringBuilder();
            try
            {
                // パッチャー自身の IsRecollectionMode フィールドへの参照を取得
                FieldReference flagRef = GetFlagFieldRef(assembly);
                log.AppendLine("[RecollectionUnlock] flag field ref: " + flagRef.FullName);

                // ── フリーモード専用コンテキスト（無条件 true）──
                PatchSimple(assembly, "FreeModeItemEveryday", "IsEnabledFlag", log);
                PatchIsFinishedReadingFile(assembly, log);
                PatchSimple(assembly, "FreeModeItemVip", "get_is_enabled", log);
                PatchSimple(assembly, "FreeModeItemLifeMode", "get_is_enabled", log);

                // ── 通常夜伽でも呼ばれるメソッド（回想中だけ true）──
                PatchSimpleConditional(assembly, "PersonalEventBlocker", "IsEnabledYotodiSkill", flagRef, log);
                PatchYotogiSkillDataMethodConditional(assembly, "IsExecPersonal", flagRef, log);
                PatchYotogiSkillDataMethodConditional(assembly, "IsExecMaid", flagRef, log);

                // ── 夜伽未経験メイドのボタン無効化を解除（無条件）──
                // playCountYotogi == 0 でも夜伽ボタンを有効にする
                PatchYotogiButtonAlwaysEnabled(assembly, log);

                // ── セーブ抑制（回想中はスキップ）──
                PatchSuppressSave(assembly, flagRef, "Serialize", 2, log);
                PatchSuppressSave(assembly, flagRef, "SerializeKasizukiOnly", 1, log);

                log.AppendLine("[RecollectionUnlock] 全パッチ完了");
            }
            catch (Exception e)
            {
                log.AppendLine("[RecollectionUnlock] 失敗: " + e);
            }
            File.WriteAllText(logPath, log.ToString());
        }

        // パッチャー自身の IsRecollectionMode フィールドを Assembly-CSharp にインポートして返す
        static FieldReference GetFlagFieldRef(AssemblyDefinition targetAssembly)
        {
            string patcherPath = typeof(RecollectionUnlockPatcher).Assembly.Location;
            AssemblyDefinition patcherAsm = AssemblyDefinition.ReadAssembly(patcherPath);
            TypeDefinition patcherType = patcherAsm.MainModule.GetType(
                "COM3D2.RecollectionUnlock.Patcher.RecollectionUnlockPatcher");
            if (patcherType == null) throw new Exception("PatcherType not found in patcher assembly");

            FieldDefinition field = null;
            foreach (FieldDefinition f in patcherType.Fields)
                if (f.Name == "IsRecollectionMode") { field = f; break; }
            if (field == null) throw new Exception("IsRecollectionMode field not found");

            return targetAssembly.MainModule.Import(field);
        }

        // ── 無条件 return true ────────────────────────────────────────

        static void PatchSimple(AssemblyDefinition assembly, string typeName, string methodName, StringBuilder log)
        {
            TypeDefinition type = FindType(assembly, typeName);
            if (type == null) throw new Exception(typeName + " not found");
            MethodDefinition method = FindMethod(type, methodName);
            if (method == null) throw new Exception(typeName + "::" + methodName + " not found");
            ReturnTrue(method);
            log.AppendLine("[RecollectionUnlock] patched: " + typeName + "::" + methodName);
        }

        static void PatchIsFinishedReadingFile(AssemblyDefinition assembly, StringBuilder log)
        {
            TypeDefinition db = FindType(assembly, "PrivateMaidMode.DataBase");
            if (db == null) throw new Exception("PrivateMaidMode.DataBase not found");
            TypeDefinition bg = null;
            foreach (TypeDefinition t in db.NestedTypes)
                if (t.Name == "BG") { bg = t; break; }
            if (bg == null) throw new Exception("BG not found");
            TypeDefinition ev = null;
            foreach (TypeDefinition t in bg.NestedTypes)
                if (t.Name == "Event") { ev = t; break; }
            if (ev == null) throw new Exception("Event not found");
            MethodDefinition method = FindMethod(ev, "IsFinishedReadingFile");
            if (method == null) throw new Exception("IsFinishedReadingFile not found");
            ReturnTrue(method);
            log.AppendLine("[RecollectionUnlock] patched: DataBase/BG/Event::IsFinishedReadingFile");
        }

        // ── 条件付き return true（フラグ=true のときだけ、それ以外は元のロジック）──

        static void PatchSimpleConditional(AssemblyDefinition assembly, string typeName, string methodName,
            FieldReference flag, StringBuilder log)
        {
            TypeDefinition type = FindType(assembly, typeName);
            if (type == null) throw new Exception(typeName + " not found");
            MethodDefinition method = FindMethod(type, methodName);
            if (method == null) throw new Exception(typeName + "::" + methodName + " not found");
            PrependFlagReturnTrue(method, flag);
            log.AppendLine("[RecollectionUnlock] patched conditional: " + typeName + "::" + methodName);
        }

        static void PatchYotogiSkillDataMethodConditional(AssemblyDefinition assembly, string methodName,
            FieldReference flag, StringBuilder log)
        {
            TypeDefinition yotogiSkill = FindType(assembly, "Yotogis.Skill");
            if (yotogiSkill == null) throw new Exception("Yotogis.Skill not found");
            TypeDefinition dataType = null;
            foreach (TypeDefinition t in yotogiSkill.NestedTypes)
                if (t.Name == "Data") { dataType = t; break; }
            if (dataType == null) throw new Exception("Yotogis.Skill/Data not found");
            MethodDefinition method = FindMethod(dataType, methodName);
            if (method == null) throw new Exception("Yotogis.Skill/Data::" + methodName + " not found");
            PrependFlagReturnTrue(method, flag);
            log.AppendLine("[RecollectionUnlock] patched conditional: Yotogis.Skill/Data::" + methodName);
        }

        // メソッド先頭に「if (IsRecollectionMode) return true;」を挿入
        static void PrependFlagReturnTrue(MethodDefinition method, FieldReference flag)
        {
            var body      = method.Body;
            var il        = body.GetILProcessor();
            var origFirst = body.Instructions[0];

            var ldsfld  = il.Create(OpCodes.Ldsfld, flag);
            var brfalse = il.Create(OpCodes.Brfalse_S, origFirst);
            var ldc1    = il.Create(OpCodes.Ldc_I4_1);
            var ret     = il.Create(OpCodes.Ret);

            il.InsertBefore(origFirst, ldsfld);
            il.InsertBefore(origFirst, brfalse);
            il.InsertBefore(origFirst, ldc1);
            il.InsertBefore(origFirst, ret);
        }

        // ── 夜伽ボタン常時有効化 ────────────────────────────────────────

        // SceneFreeModeSelectManager.Start 内の
        // 「playCountYotogi == 0 なら夜伽ボタンを無効化」するコードを無効化する。
        // brtrue（≠0 でスキップ）→ br（無条件スキップ）に差し替えることで、
        // 夜伽未経験メイドでも回想から夜伽を選択できるようにする。
        static void PatchYotogiButtonAlwaysEnabled(AssemblyDefinition assembly, StringBuilder log)
        {
            TypeDefinition type = FindType(assembly, "SceneFreeModeSelectManager");
            if (type == null) throw new Exception("SceneFreeModeSelectManager not found");
            MethodDefinition method = FindMethod(type, "Start");
            if (method == null) throw new Exception("SceneFreeModeSelectManager::Start not found");

            var il = method.Body.GetILProcessor();
            var instructions = method.Body.Instructions;

            for (int i = 0; i < instructions.Count - 1; i++)
            {
                var ins = instructions[i];
                if (ins.OpCode != OpCodes.Callvirt) continue;
                var mr = ins.Operand as MethodReference;
                if (mr == null || mr.Name != "get_playCountYotogi") continue;

                var next = instructions[i + 1];
                if (next.OpCode != OpCodes.Brtrue && next.OpCode != OpCodes.Brtrue_S) continue;

                var target = (Instruction)next.Operand;
                // brtrue はスタックから int をポップしてジャンプするが、
                // br はポップしないため pop を挿入してスタック整合性を保つ。
                // 結果: get_playCountYotogi / pop / br → 常にスキップ
                il.Replace(next, il.Create(OpCodes.Br, target));
                il.InsertBefore(instructions[i + 1], il.Create(OpCodes.Pop));
                log.AppendLine("[RecollectionUnlock] patched: SceneFreeModeSelectManager::Start (yotogi button always enabled)");
                return;
            }
            throw new Exception("playCountYotogi pattern not found in SceneFreeModeSelectManager::Start");
        }

        // ── セーブ抑制（フラグ中はセーブをスキップ）─────────────────────

        static void PatchSuppressSave(AssemblyDefinition assembly, FieldReference flag,
            string methodName, int paramCount, StringBuilder log)
        {
            TypeDefinition gameMain = FindType(assembly, "GameMain");
            if (gameMain == null) throw new Exception("GameMain not found");

            MethodDefinition method = null;
            foreach (MethodDefinition m in gameMain.Methods)
                if (m.Name == methodName && m.Parameters.Count == paramCount) { method = m; break; }
            if (method == null) throw new Exception("GameMain::" + methodName + " not found");

            var body      = method.Body;
            var il        = body.GetILProcessor();
            var origFirst = body.Instructions[0];

            var ldsfld  = il.Create(OpCodes.Ldsfld, flag);
            var brfalse = il.Create(OpCodes.Brfalse_S, origFirst);
            var ldc0    = il.Create(OpCodes.Ldc_I4_0);
            var ret     = il.Create(OpCodes.Ret);

            il.InsertBefore(origFirst, ldsfld);
            il.InsertBefore(origFirst, brfalse);
            il.InsertBefore(origFirst, ldc0);
            il.InsertBefore(origFirst, ret);

            log.AppendLine("[RecollectionUnlock] patched: GameMain::" + methodName + " (suppress save)");
        }

        // ── ユーティリティ ───────────────────────────────────────────

        static TypeDefinition FindType(AssemblyDefinition assembly, string fullName)
        {
            foreach (TypeDefinition t in assembly.MainModule.Types)
                if (t.FullName == fullName || t.Name == fullName) return t;
            return null;
        }

        static MethodDefinition FindMethod(TypeDefinition type, string name)
        {
            foreach (MethodDefinition m in type.Methods)
                if (m.Name == name) return m;
            return null;
        }

        static void ReturnTrue(MethodDefinition method)
        {
            MethodBody body = method.Body;
            body.Instructions.Clear();
            body.Variables.Clear();
            body.ExceptionHandlers.Clear();
            body.InitLocals = false;
            body.MaxStackSize = 1;
            ILProcessor il = body.GetILProcessor();
            il.Append(il.Create(OpCodes.Ldc_I4_1));
            il.Append(il.Create(OpCodes.Ret));
        }
    }
}
