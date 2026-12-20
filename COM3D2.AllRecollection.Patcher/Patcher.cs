using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace COM3D2.RecollectionUnlock.Patcher
{
    public static class RecollectionUnlockPatcher
    {
        // 対象の DLL。Sybaris はこのフィールドを、BepInEx（COM3D2.5）は下の TargetDLLs プロパティを見る
        public static readonly string[] TargetAssemblyNames = { "Assembly-CSharp.dll" };

        // BepInEx はこのプロパティ（型は IEnumerable<string>）が無いとパッチャーとして読み込まない
        public static IEnumerable<string> TargetDLLs { get { return TargetAssemblyNames; } }

        // プラグインが設定するフラグ（回想モード中 = true）
        // Assembly-CSharp のパッチ済みメソッドはここを直接参照する
        public static bool IsRecollectionMode = false;

        // セーブ抑制パッチ（Serialize / SerializeKasizukiOnly）が両方適用できたか。
        // false のときプラグインはスキル・性癖を一時付与しない。
        public static bool SaveGuardApplied = false;

        // ログに書く目印。プラグインはこの行の有無でもセーブ抑制の成否を確認する
        // （パッチ時と実行時で static フィールドが共有されない環境への保険）
        public const string SaveGuardOkMarker = "[RecollectionUnlock] save guard: OK";
        public const string LogFileName       = "RecollectionUnlock.log";

        public static void Patch(AssemblyDefinition assembly)
        {
            string logPath = Path.Combine(
                Path.GetDirectoryName(typeof(RecollectionUnlockPatcher).Assembly.Location),
                LogFileName);

            StringBuilder log = new StringBuilder();
            int failed = 0;

            // パッチャー自身の IsRecollectionMode フィールドへの参照を取得
            // （条件付きパッチはすべてこれに依存するため、失敗時は無条件パッチだけ適用する）
            FieldReference flagRef = null;
            try
            {
                flagRef = GetFlagFieldRef(assembly);
                log.AppendLine("[RecollectionUnlock] flag field ref: " + flagRef.FullName);
            }
            catch (Exception e)
            {
                failed++;
                log.AppendLine("[RecollectionUnlock] 失敗: flag field ref: " + e);
            }

            // ── フリーモード専用コンテキスト（無条件 true）──
            // パッチは個別に適用し、ゲーム更新で1つが失敗しても残りは適用する
            failed += Run(log, "FreeModeItemEveryday::IsEnabledFlag",
                () => PatchSimple(assembly, "FreeModeItemEveryday", "IsEnabledFlag", log));
            failed += Run(log, "IsFinishedReadingFile",
                () => PatchIsFinishedReadingFile(assembly, log));
            failed += Run(log, "FreeModeItemVip::get_is_enabled",
                () => PatchSimple(assembly, "FreeModeItemVip", "get_is_enabled", log));
            failed += Run(log, "FreeModeItemLifeMode::get_is_enabled",
                () => PatchLifeModeIsEnabled(assembly, log));

            // ── 夜伽未経験メイドのボタン無効化を解除（無条件）──
            // playCountYotogi == 0 でも夜伽ボタンを有効にする
            failed += Run(log, "SceneFreeModeSelectManager::Start",
                () => PatchYotogiButtonAlwaysEnabled(assembly, log));

            if (flagRef != null)
            {
                // ── 通常夜伽でも呼ばれるメソッド（回想中だけ true）──
                // 性格による制限（PersonalEventBlocker::IsEnabledYotodiSkill / Skill.Data::IsExecPersonal）は
                // 解除しない。解除すると他性格用の同名スキルが一覧に並び、選択時にクラッシュするため（Issue #7）。
                failed += Run(log, "Yotogis.Skill/Data::IsExecMaid",
                    () => PatchYotogiSkillDataMethodConditional(assembly, "IsExecMaid", flagRef, log));

                // ── 互換メイド（CM3D2形式）の回想夜伽：関係・性経験の制限を回想中だけ解除 ──
                failed += Run(log, "Yotogis.Skill/Old/Data::IsExecMaidForFreeMode",
                    () => PatchOldSkillFreeModeConditional(assembly, flagRef, log));

                // ── セーブ抑制（回想中はスキップ）──
                int saveFailed = 0;
                saveFailed += Run(log, "GameMain::Serialize",
                    () => PatchSuppressSave(assembly, flagRef, "Serialize", 2, log));
                saveFailed += Run(log, "GameMain::SerializeKasizukiOnly",
                    () => PatchSuppressSave(assembly, flagRef, "SerializeKasizukiOnly", 1, log));
                failed += saveFailed;
                SaveGuardApplied = (saveFailed == 0);
            }

            log.AppendLine(SaveGuardApplied
                ? SaveGuardOkMarker
                : "[RecollectionUnlock] save guard: NG（回想夜伽でのスキル・性癖の一時付与は無効になります）");

            log.AppendLine(failed == 0
                ? "[RecollectionUnlock] 全パッチ完了"
                : "[RecollectionUnlock] 完了（失敗 " + failed + " 件）");
            try { File.WriteAllText(logPath, log.ToString()); } catch { }
        }

        // パッチ1件を実行し、失敗したらログに残して 1 を返す
        static int Run(StringBuilder log, string name, Action action)
        {
            try
            {
                action();
                return 0;
            }
            catch (Exception e)
            {
                log.AppendLine("[RecollectionUnlock] 失敗: " + name + ": " + e);
                return 1;
            }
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

        // COM3D2.5 の is_enabled は、実行回数のほかに新旧ボディの条件も見る。無条件に true にすると、
        // ボディの合わないメイドで再生できてしまうので、実行回数の判定だけを常に通す（性格のメイドがいるかの判定も残る）。
        // COM3D2（2.x）は従来どおり、全体を true にする。
        static void PatchLifeModeIsEnabled(AssemblyDefinition assembly, StringBuilder log)
        {
            TypeDefinition type = FindType(assembly, "FreeModeItemLifeMode");
            if (type == null || FindMethod(type, "IsCorrectMaidPersonal") == null)  // 2.5 だけにあるメソッド
            {
                PatchSimple(assembly, "FreeModeItemLifeMode", "get_is_enabled", log);
                return;
            }
            MethodDefinition method = FindMethod(type, "get_is_enabled");
            if (method == null) throw new Exception("FreeModeItemLifeMode::get_is_enabled not found");
            foreach (Instruction ins in method.Body.Instructions)
            {
                var mr = ins.Operand as MethodReference;
                if (mr == null || mr.Name != "GetScenarioExecuteCount") continue;
                // 戻り値（実行回数）を捨てて 1 に置き換える
                var il = method.Body.GetILProcessor();
                il.InsertAfter(ins, il.Create(OpCodes.Ldc_I4_1));
                il.InsertAfter(ins, il.Create(OpCodes.Pop));
                log.AppendLine("[RecollectionUnlock] patched: FreeModeItemLifeMode::get_is_enabled (execute count only)");
                return;
            }
            throw new Exception("GetScenarioExecuteCount not found in FreeModeItemLifeMode::get_is_enabled");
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

        // ── 互換メイドの回想夜伽スキル判定 ─────────────────────────────

        // Yotogis.Skill/Old/Data::IsExecMaidForFreeMode は
        //   if (!IsExecRelation(...) || !IsExecSeikeiken(...)) return false;
        //   （夜伽クラスの DLC 有効チェック）
        //   return true;
        // という構造。回想中は関係・性経験のチェックだけを飛ばし、DLC チェックは残す。
        // 先頭に「if (IsRecollectionMode) goto 性経験チェック成功時の分岐先;」を挿入する。
        static void PatchOldSkillFreeModeConditional(AssemblyDefinition assembly, FieldReference flag,
            StringBuilder log)
        {
            TypeDefinition yotogiSkill = FindType(assembly, "Yotogis.Skill");
            if (yotogiSkill == null) throw new Exception("Yotogis.Skill not found");
            TypeDefinition oldType = FindNested(yotogiSkill, "Old");
            if (oldType == null) throw new Exception("Yotogis.Skill/Old not found");
            TypeDefinition dataType = FindNested(oldType, "Data");
            if (dataType == null) throw new Exception("Yotogis.Skill/Old/Data not found");
            MethodDefinition method = FindMethod(dataType, "IsExecMaidForFreeMode");
            if (method == null) throw new Exception("Yotogis.Skill/Old/Data::IsExecMaidForFreeMode not found");

            // 「call IsExecSeikeiken」直後の brtrue の分岐先 = 関係・性経験チェックを通過した地点
            var instructions = method.Body.Instructions;
            Instruction passTarget = null;
            for (int i = 0; i < instructions.Count - 1; i++)
            {
                var mr = instructions[i].Operand as MethodReference;
                if (instructions[i].OpCode != OpCodes.Call || mr == null || mr.Name != "IsExecSeikeiken") continue;
                var next = instructions[i + 1];
                if (next.OpCode == OpCodes.Brtrue || next.OpCode == OpCodes.Brtrue_S)
                    passTarget = (Instruction)next.Operand;
                break;
            }
            if (passTarget == null)
                throw new Exception("IsExecSeikeiken pattern not found in IsExecMaidForFreeMode");

            var il        = method.Body.GetILProcessor();
            var origFirst = instructions[0];
            il.InsertBefore(origFirst, il.Create(OpCodes.Ldsfld, flag));
            il.InsertBefore(origFirst, il.Create(OpCodes.Brtrue, passTarget));
            log.AppendLine("[RecollectionUnlock] patched conditional: Yotogis.Skill/Old/Data::IsExecMaidForFreeMode");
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

        static TypeDefinition FindNested(TypeDefinition type, string name)
        {
            foreach (TypeDefinition t in type.NestedTypes)
                if (t.Name == name) return t;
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
