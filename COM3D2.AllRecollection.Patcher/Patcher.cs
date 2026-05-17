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

        public static void Patch(AssemblyDefinition assembly)
        {
            string logPath = Path.Combine(
                Path.GetDirectoryName(typeof(RecollectionUnlockPatcher).Assembly.Location),
                "RecollectionUnlock.log");

            StringBuilder log = new StringBuilder();
            try
            {
                // ストーリー・日常: セーブデータフラグチェック → true
                PatchSimple(assembly, "FreeModeItemEveryday", "IsEnabledFlag", log);
                // プライベートモード: KAGスクリプト通過記録チェック → true
                PatchIsFinishedReadingFile(assembly, log);
                // Hイベント: 夜伽実績チェック → true
                PatchSimple(assembly, "FreeModeItemVip", "get_is_enabled", log);
                // ライフモード: 実行回数チェック → true
                PatchSimple(assembly, "FreeModeItemLifeMode", "get_is_enabled", log);
                // 夜伽: 個人別スキルブロック → true
                PatchSimple(assembly, "PersonalEventBlocker", "IsEnabledYotodiSkill", log);
                // 夜伽: 個人タイプ制限 → true
                PatchYotogiSkillDataMethod(assembly, "IsExecPersonal", log);
                // 夜伽: メイドステータス制限 → true
                PatchYotogiSkillDataMethod(assembly, "IsExecMaid", log);
                log.AppendLine("[RecollectionUnlock] 全パッチ完了");
            }
            catch (Exception e)
            {
                log.AppendLine("[RecollectionUnlock] 失敗: " + e);
            }
            File.WriteAllText(logPath, log.ToString());
        }

        // 単純な return true パッチ（トップレベルクラス）
        static void PatchSimple(AssemblyDefinition assembly, string typeName, string methodName, StringBuilder log)
        {
            TypeDefinition type = FindType(assembly, typeName);
            if (type == null) throw new Exception(typeName + " not found");
            MethodDefinition method = FindMethod(type, methodName);
            if (method == null) throw new Exception(typeName + "::" + methodName + " not found");
            ReturnTrue(method);
            log.AppendLine("[RecollectionUnlock] patched: " + typeName + "::" + methodName);
        }

        // Yotogis.Skill/Data のメソッドを return true にパッチ
        static void PatchYotogiSkillDataMethod(AssemblyDefinition assembly, string methodName, StringBuilder log)
        {
            TypeDefinition yotogiSkill = FindType(assembly, "Yotogis.Skill");
            if (yotogiSkill == null) throw new Exception("Yotogis.Skill not found");
            TypeDefinition dataType = null;
            foreach (TypeDefinition t in yotogiSkill.NestedTypes)
                if (t.Name == "Data") { dataType = t; break; }
            if (dataType == null) throw new Exception("Yotogis.Skill/Data not found");
            MethodDefinition method = FindMethod(dataType, methodName);
            if (method == null) throw new Exception("Yotogis.Skill/Data::" + methodName + " not found");
            ReturnTrue(method);
            log.AppendLine("[RecollectionUnlock] patched: Yotogis.Skill/Data::" + methodName);
        }

        // PrivateMaidMode.DataBase/BG/Event.IsFinishedReadingFile → true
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

        // FreeSkillSelect.CreateButtonData:
        // maid.status.yotogiSkill.datas.GetKeyArray() を
        // HashSet<int>.CopyTo で int[] に変換して差し替え
        //   ldsfld enabledSkillIds
        //   callvirt get_Count()          → count(int)
        //   newarr int32                  → int[count]
        //   stloc.s tmpArr
        //   ldsfld enabledSkillIds
        //   ldloc.s tmpArr
        //   callvirt CopyTo(int[])
        //   ldloc.s tmpArr                → int[]（結果）
        static void PatchCreateButtonData(AssemblyDefinition assembly, StringBuilder log)
        {
            TypeDefinition fssType = FindType(assembly, "FreeSkillSelect");
            if (fssType == null) throw new Exception("FreeSkillSelect not found");
            MethodDefinition method = FindMethod(fssType, "CreateButtonData");
            if (method == null) throw new Exception("CreateButtonData not found");

            // Yotogis.Skill::enabledSkillIds フィールド
            TypeDefinition yotogiSkillType = FindType(assembly, "Yotogis.Skill");
            if (yotogiSkillType == null) throw new Exception("Yotogis.Skill not found");
            FieldDefinition enabledField = null;
            foreach (FieldDefinition f in yotogiSkillType.Fields)
                if (f.Name == "enabledSkillIds") { enabledField = f; break; }
            if (enabledField == null) throw new Exception("enabledSkillIds not found");

            // フィールドの型 (HashSet<int>) をDeclaringTypeとして使う
            // enabledField.FieldType は既に GenericInstanceType(HashSet<int>)
            var hashSetIntType = enabledField.FieldType;

            // System.Core から HashSet<T> の定義を取得してメソッドをインポート
            AssemblyNameReference systemCoreRef = null;
            foreach (var r in assembly.MainModule.AssemblyReferences)
                if (r.Name == "System.Core") { systemCoreRef = r; break; }
            if (systemCoreRef == null) throw new Exception("System.Core ref not found");
            AssemblyDefinition systemCore = assembly.MainModule.AssemblyResolver.Resolve(systemCoreRef);
            TypeDefinition hashSetTypeDef = systemCore.MainModule.GetType("System.Collections.Generic.HashSet`1");

            // get_Count() : int
            MethodDefinition getCountDef = null;
            foreach (MethodDefinition m in hashSetTypeDef.Methods)
                if (m.Name == "get_Count") { getCountDef = m; break; }
            if (getCountDef == null) throw new Exception("HashSet.get_Count not found");
            var importedGetCount = assembly.MainModule.Import(getCountDef);
            var getCountRef = new MethodReference(
                importedGetCount.Name,
                importedGetCount.ReturnType,  // int (具体型)
                hashSetIntType)
            { HasThis = true };

            // CopyTo(T[]) : void  ※ T[] はフィールド定義から取得した型パラメータ参照
            MethodDefinition copyToDef = null;
            foreach (MethodDefinition m in hashSetTypeDef.Methods)
                if (m.Name == "CopyTo" && m.Parameters.Count == 1) { copyToDef = m; break; }
            if (copyToDef == null) throw new Exception("HashSet.CopyTo not found");
            var importedCopyTo = assembly.MainModule.Import(copyToDef);
            var copyToRef = new MethodReference(
                importedCopyTo.Name,
                importedCopyTo.ReturnType,  // void (具体型)
                hashSetIntType)
            { HasThis = true };
            foreach (ParameterDefinition p in importedCopyTo.Parameters)
                copyToRef.Parameters.Add(new ParameterDefinition(p.ParameterType)); // T[]

            // 差し替え対象を検索
            var body = method.Body;
            var il = body.GetILProcessor();
            var instrs = body.Instructions;

            int idx = -1;
            for (int i = 0; i < instrs.Count - 4; i++)
            {
                if (instrs[i].OpCode.Code == Code.Ldarg_0
                    && instrs[i + 1].OpCode.Code == Code.Callvirt
                    && instrs[i + 1].Operand != null
                    && instrs[i + 1].Operand.ToString().Contains("get_status")
                    && instrs[i + 2].OpCode.Code == Code.Callvirt
                    && instrs[i + 2].Operand != null
                    && instrs[i + 2].Operand.ToString().Contains("get_yotogiSkill")
                    && instrs[i + 4].OpCode.Code == Code.Callvirt
                    && instrs[i + 4].Operand != null
                    && instrs[i + 4].Operand.ToString().Contains("GetKeyArray"))
                {
                    idx = i;
                    break;
                }
            }
            if (idx == -1) throw new Exception("Target sequence not found in CreateButtonData");

            // 一時ローカル変数 (int[]) を追加
            var tmpVar = new VariableDefinition(new ArrayType(assembly.MainModule.TypeSystem.Int32));
            body.Variables.Add(tmpVar);

            // 8命令を挿入して元の5命令を除去
            var i0 = il.Create(OpCodes.Ldsfld, assembly.MainModule.Import(enabledField));
            var i1 = il.Create(OpCodes.Callvirt, getCountRef);
            var i2 = il.Create(OpCodes.Newarr, assembly.MainModule.TypeSystem.Int32);
            var i3 = il.Create(OpCodes.Stloc, tmpVar);
            var i4 = il.Create(OpCodes.Ldsfld, assembly.MainModule.Import(enabledField));
            var i5 = il.Create(OpCodes.Ldloc, tmpVar);
            var i6 = il.Create(OpCodes.Callvirt, copyToRef);
            var i7 = il.Create(OpCodes.Ldloc, tmpVar);

            il.InsertBefore(instrs[idx], i0);
            il.InsertBefore(instrs[idx], i1);
            il.InsertBefore(instrs[idx], i2);
            il.InsertBefore(instrs[idx], i3);
            il.InsertBefore(instrs[idx], i4);
            il.InsertBefore(instrs[idx], i5);
            il.InsertBefore(instrs[idx], i6);
            il.InsertBefore(instrs[idx], i7);
            // 元の5命令を除去（挿入後 idx+8 の位置）
            for (int j = 0; j < 5; j++)
                il.Remove(instrs[idx + 8]);

            log.AppendLine("[RecollectionUnlock] patched: FreeSkillSelect::CreateButtonData (HashSet.CopyTo)");
        }

        // FreeSkillSelect.CreateButtonData: ステージ可用チェックを無効化
        // ldloc.s V_17(ステージ発見フラグ) + brtrue "include" → br "include" に置換
        static void PatchCreateButtonDataStageCheck(AssemblyDefinition assembly, StringBuilder log)
        {
            TypeDefinition fssType = FindType(assembly, "FreeSkillSelect");
            if (fssType == null) throw new Exception("FreeSkillSelect not found");
            MethodDefinition method = FindMethod(fssType, "CreateButtonData");
            if (method == null) throw new Exception("CreateButtonData not found");

            var body = method.Body;
            var il = body.GetILProcessor();
            var instrs = body.Instructions;

            // パターン: ldloc.s + brtrue + br の組み合わせを検索
            int idx = -1;
            for (int i = 0; i < instrs.Count - 2; i++)
            {
                var codeA = instrs[i].OpCode.Code;
                var codeB = instrs[i+1].OpCode.Code;
                var codeC = instrs[i+2].OpCode.Code;
                bool aIsLdloc  = (codeA == Code.Ldloc_S || codeA == Code.Ldloc);
                bool bIsBrtrue = (codeB == Code.Brtrue_S || codeB == Code.Brtrue);
                bool cIsBr     = (codeC == Code.Br_S     || codeC == Code.Br);
                if (aIsLdloc && bIsBrtrue && cIsBr) { idx = i; break; }
            }
            if (idx == -1) throw new Exception("Stage check branch not found in CreateButtonData");

            // brtrue の飛び先（スキル採用パス）
            Instruction includeTarget = instrs[idx+1].Operand as Instruction;

            // ldloc.s と brtrue を除去し、代わりに無条件 br を挿入
            Instruction newBr = il.Create(OpCodes.Br, includeTarget);
            il.InsertBefore(instrs[idx], newBr);
            il.Remove(instrs[idx+1]); // ldloc.s
            il.Remove(instrs[idx+2]); // brtrue
            // IL_0280: br IL_02ba は到達不能になるが残しても問題なし

            log.AppendLine("[RecollectionUnlock] patched: FreeSkillSelect::CreateButtonData (stage check bypass)");
        }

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
