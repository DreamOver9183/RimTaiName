# RimTaiName 專案知識庫

RimWorld 1.6 Mod：在原版命名視窗（`Dialog_NamePawn`）加上鎖頭與「翻譯姓名」，把小人的英文姓名轉成臺灣繁體中文譯名。翻譯順序為個人快取 → 內建字典 → Gemini API。

*   **設計與決策：** `RimTaiName 開發計畫書 v3.markdown`（唯一的設計依據，v1／v2 只是歷史）。
*   **工作清單與進度：** `RimTaiName 實作計畫.markdown`。完成一個 Step 就打勾，並同步更新 v3 §2「現況總覽」。
*   **資料來源說明：** `NameTable/README.md`、`NameTable/translations/README.md`。
*   使用者以臺灣繁體中文溝通；文件、註解以外的說明一律用繁體中文。

---

## 環境

| 項目 | 值 |
| :--- | :--- |
| 開發機遊戲 | `D:\SteamLibrary\steamapps\common\RimWorld`（**1.7.5041 rev1065**，Waylith 引擎、.NET 10）。`Mods\RimTaiName` 目前是發布檔解壓出的一般資料夾（不是 junction）；開發機也訂閱了本 Mod 的創意工坊版本 |
| 1.6 參考快照 | `D:\Claude Code\RimWorldRefs\1.6.4871\`（`RimWorldWin64_Data\Managed\`、`Version.txt`），net472 建置用，csproj 屬性 `RimWorld16Dir` |
| 遊戲 DLL | 1.7 在遊戲根目錄（`Assembly-CSharp.dll`、`UnityStubs.dll`、`Waylith.dll`，沒有 `RimWorldWin64_Data`），屬性 `RimWorld17RefDir`；1.6 見快照。反編譯原始碼（1.6）：https://github.com/Dyyrlysh/RimworldDecompile |
| Harmony | Workshop 2009463077（Mod 3.0.5，屬性 `HarmonyModDir`）：`1.6/Assemblies/0Harmony.dll` 2.4.3、`1.7/Assemblies/0Harmony.dll` 3.0.0；**測試機 2.4.2，1.6 版只能用 2.4.2 已有的 API** |
| 測試機 | 另一台電腦，`E:\SteamLibrary`，386 個 Mod。使用者回傳 `Player.log` 到 `TestLog/`（已 gitignore） |
| SDK | .NET 10 SDK 10.0.402；Python 3.12；gh 2.98（帳號 DreamOver9183）；Antigravity CLI `%LOCALAPPDATA%\agy\bin\agy.exe` |
| 遠端 | https://github.com/DreamOver9183/RimTaiName（**Public**），預設分支 `main` |

---

## 架構規範

```
Source/RimTaiName/
├── Core/        Mod 進入點（建立所有服務）、設定與設定頁、ApiKeyStore、DpapiNative、KeyRedactor、ModLog、UiJob、
│                GeminiMessages（可用遊戲型別；DpapiNative、KeyRedactor、UiJob 除外）
├── Pipeline/    翻譯管線，純 C#：NameKey、SpecialFormRule、NameSanitizer、BuiltInDictionary、PersonalNameCache、
│                NickAliasResolver、NameProcessorService、NameRequest（資料契約）、NameDialogSession（命名視窗的狀態判斷）
├── Llm/         Gemini，純 C#：GeminiInteractionsClient（傳輸）、GeminiNameTranslator（ILlmClient）、PromptBuilder、
│                RequestGate、MiniJson、ModelId、QuotaResetClock
└── UI_Patches/  Harmony patch（Patch_Dialog_NamePawn）、反射存取（NamePawnAccess）、視窗狀態（DialogState）、
                 翻譯／生成／還原／學習流程（DialogTranslation）、小人背景讀取（PawnContextReader）；遊戲型別
Prompts/NameRules_zhTW.txt  翻譯規則（C# 與 Python 共用）
Source/RimTaiName.Tests/   xUnit，net10.0，以連結方式編譯 Pipeline/**、Llm/**、Core/KeyRedactor.cs、Core/UiJob.cs、Core/DpapiNative.cs
```

*   **兩個建置目標（1.1.0 起）：** `RimTaiName.csproj` 一次建置 net472（→ `1.6/Assemblies`，參考 1.6 快照與 Harmony 2）與 net10.0（→ `1.7/Assemblies`，參考 `Assembly-CSharp`、`UnityStubs`、Harmony 3，不參考 `UnityEngine*`）。`LoadFolders.xml` 的 `v1.6`／`v1.7` 各載入 `/` 加對應資料夾。版本差異只能在 `Core/`、`UI_Patches/` 用 `#if NET472` 分開，`Pipeline/`、`Llm/` 不得有 `#if`；目前只用在 `ServicePointManager` 與 `GUI.PasswordField` 的長度上限。DLL 不寫入 commit SHA（`IncludeSourceRevisionInInformationalVersion=false`），相同原始碼建置出的位元組相同。

*   **服務的建立：** 全部在 `RimTaiNameMod` 建構子建立並以靜態屬性公開（`Settings`、`Cache`、`Dictionary`、`Processor`、`Prompts`、`Gemini`、`Translator`、`Gate`）。資料檔路徑一律取自 `content.RootDir`（Mod 資料夾）或 `GenFilePaths.ConfigFolderPath`（使用者資料）。
*   **純 C# 層（`Pipeline/`、`Llm/`、`Core/KeyRedactor.cs`、`Core/UiJob.cs`）：**
    *   不引用 `Verse`、`RimWorld`、`UnityEngine`、`HarmonyLib`，也不自己寫記錄；錯誤以回傳值交給呼叫端。
    *   必須同時能在 net472（遊戲 Mono）與 net10.0（測試）編譯。禁用：`record`、`init`、`Span`、`System.Text.Json`、`HashCode`、`string.Contains(char)`、`ServicePointManager`（net10 過時）。
    *   檔案路徑由呼叫端傳入，不自己找 `GenFilePaths`。
*   **執行緒：** 背景執行緒只產生純資料、寫入記憶體快取（加 lock）。`Messages`、`Find.*`、`Translate()`、寫入 `NameContext.current`、快取存檔只在主執行緒。
*   **零存檔污染：** 不新增 `ThingComp`、`WorldComponent`、`GameComponent`，只透過原版流程寫入 `Pawn.Name`。
*   **UI：** 只用純文字、Keyed 語言檔與原版 `Widgets`（IMGUI 字型不支援 Emoji）。新字串同時加到 `Languages/ChineseTraditional` 與 `Languages/English` 的 `RimTaiName_Keys.xml`。
*   **記錄：** 一律經 `Core/ModLog`，訊息先過 `ApiKeyStore.Redact`。訊息前綴 `[RimTaiName]`。

### API Key 規則（不可違反）

*   **可讀取金鑰明文的程式只有三處：** `ApiKeyStore` 內部（含 `Redact`）、`GeminiInteractionsClient`（注入的 `Func<string>`，送出時才取用）、設定頁按「顯示」時。
*   金鑰只放 `x-goog-api-key` 標頭，絕不放網址、記錄、例外訊息、Prompt、Mod 設定 XML。
*   端點寫死 `https://generativelanguage.googleapis.com`；`AllowAutoRedirect = false`；不覆寫 TLS 驗證；模型代號必須符合 `^[a-z0-9]+(?:[.-][a-z0-9]+)*$`。
*   金鑰樣式：舊式 `AIza[0-9A-Za-z_-]{35}`；2026-05 起 AI Studio 新金鑰 `AQ\.[0-9A-Za-z_.-]{20,}`（實測長度 53，打包掃描用這個寬鬆版）。`KeyRedactor` 的 `AQ.` 樣式要求結尾不是 `.`，以免吞掉句號。遮蔽格式為「前綴…末 4 碼」。
*   Windows 用 DPAPI（CurrentUser）存 `Config/RimTaiName_ApiKey.dat`；非 Windows 一律只在本次遊戲期間記憶。DPAPI 由 `Core/DpapiNative` 以 P/Invoke 呼叫 `crypt32`（.NET 10 共用框架沒有 `ProtectedData`），資料格式與 `ProtectedData` 相同，1.0.x 存下的檔案可直接讀取；它只由 `ApiKeyStore` 呼叫，用完的明文緩衝一律清為 0。
*   **開發用金鑰：** 專案根目錄的 `RimTaiName_KEY_01.txt`（gitignore 規則 `*_KEY_*.txt`）。只能由腳本或測試在程式內讀取，**絕不 `cat`／`Get-Content` 印出、不貼進對話、不寫入任何檔案或 PR**。檢查格式時只輸出布林值與長度。
*   **金鑰驗證：** 只接受可列印 ASCII（`!`～`~`）、20～256 字，不檢查前綴（金鑰要放進 HTTP 標頭，且 Google 改過格式）。
*   **測試中的假金鑰：** 一律在執行時串接組出（例如 `"AI" + "za" + new string('x', 31) + …`），原始碼裡不得出現符合金鑰樣式的字面值；本 repo 是 Public，GitHub secret scanning 會攔截或警示。

---

## 常用指令

PowerShell 5.1 沒有 `&&`；以下指令在專案根目錄執行。

| 用途 | 指令 |
| :--- | :--- |
| 建置（typecheck） | `dotnet build Source/RimTaiName/RimTaiName.csproj -c Release -warnaserror`（產生 1.6 與 1.7 兩個 DLL；路徑不同時加 `-p:RimWorld16Dir=…`、`-p:RimWorld17RefDir=…`、`-p:HarmonyModDir=…`，缺檔時建置前就會報錯並寫出屬性名稱） |
| C# lint | `dotnet format Source/RimTaiName/RimTaiName.csproj --verify-no-changes`（測試專案同理） |
| 單元測試 | `dotnet test --project Source/RimTaiName.Tests`（Microsoft.Testing.Platform，由根目錄 `global.json` 啟用） |
| 即時 API 測試 | `$env:RIMTAINAME_KEY_FILE = (Resolve-Path RimTaiName_KEY_01.txt).Path; dotnet test --project Source/RimTaiName.Tests --filter-trait "Category=Live"; $env:RIMTAINAME_KEY_FILE = $null`。每次用掉約 4 次請求額度；未設環境變數時這些測試自動略過。另設 `$env:RIMTAINAME_MODEL = '<id>'` 可換模型（用完一樣設回 `$null`） |
| 語言檔 lint | `python -I Tools/check_keys.py`：兩種語言的鍵與 `{0}` 一致、程式引用的 `"RimTaiName_…"` 都有定義。用列舉組出的動態鍵要登記在腳本的 `DYNAMIC` |
| Python 語法檢查 | `python -I -m py_compile Tools/<file>.py`（沒有安裝 ruff／pyflakes） |
| PowerShell 語法檢查 | `[System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$null, [ref]$errors)`（沒有 PSScriptAnalyzer） |
| 打包 | `powershell -NoProfile -ExecutionPolicy Bypass -File Tools/package_mod.ps1` → `dist/RimTaiName/`、`dist/RimTaiName.zip`（含建置與金鑰掃描；`-NoBuild` 略過建置） |
| 金鑰稽核（測試機） | 把 `Tools/audit_key_leak.ps1` 複製到測試機，在 **PowerShell**（不是 cmd）執行 `powershell -NoProfile -ExecutionPolicy Bypass -File audit_key_leak.ps1`；結束碼 0 乾淨、1 找到金鑰、2 找不到資料夾、3 有檔案讀不到。1.7 的 log 在 `Logs\`，腳本會一併掃描並列出 `log: <路徑>`；要在關閉遊戲後執行。自我測試：`Tools/test_audit_key_leak.ps1`（16 個情境） |
| 打包腳本自我測試 | `powershell -NoProfile -ExecutionPolicy Bypass -File Tools/test_package_mod.ps1`（改動打包腳本時執行，14 個情境） |
| 重新產生字典 | `python -I Tools/merge_dictionary.py` |
| 字典校對 | `python -I Tools/review_sheet.py export` → 填 `review_sheet.csv` 的 suggestion／reason／decision（fix／keep）→ `python -I Tools/review_sheet.py apply` → 重新產生字典與 fixture。流程見 `NameTable/translations/README.md` |
| 規則一致性 fixture | `python -I Tools/export_rule_fixtures.py` → `Source/RimTaiName.Tests/Fixtures/rules.tsv`。改 `name_rules.py` 或重新產生字典後都要重跑，再 `dotnet test` 確認 C# 的 `NameKey`／`SpecialFormRule`／`NameSanitizer.Check` 與 Python 逐筆一致 |
| 批次翻譯名字 | `python -I Tools/agy_translate.py <in.csv> <out.csv> --workers 8`（可接續） |
| PR 自動審查 | `python -I Tools/agy_review.py <PR#> --post` |
| 遊戲記錄 | `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\`：1.7 在 `Logs\Player.log`（上一場 `Logs\Player-prev.log`），1.6 在資料夾根目錄 |
| 上架／更新創意工坊 | 打包後把 `dist/RimTaiName.zip` 解到測試機的 `Mods\RimTaiName`（一般資料夾）→ 開發模式 → Mod 清單選本 Mod → 「上傳到 Steam 創意工坊」。上傳後把 `About/PublishedFileId.txt` 拷回專案並 commit。頁面說明貼 `Docs/Workshop_*.txt`（BBCode）。更新版：先加 `modVersion`，上傳後在 Steam 頁面把變更記錄改成 `Docs/Workshop_ChangeNotes.txt` 的內容 |

---

## 開發流程 SOP（每完成一個獨立模組或可測試單元，依序執行，不可跳過）

1.  **自我審查與測試：** 在功能分支（`feat/<短名>`、`fix/<短名>`）上執行 build（`-warnaserror`）、`dotnet format --verify-no-changes`、`dotnet test --project Source/RimTaiName.Tests`、`python -I Tools/check_keys.py`，以及變更檔案的 Python／PowerShell 語法檢查；改到 `Llm/` 時加跑即時 API 測試，改到打包腳本時跑 `test_package_mod.ps1`；自己讀一次 diff 做初步 Code Review。
2.  **發起 PR：** `git push -u origin <branch>`，`gh pr create --base main`。內文附變更摘要與測試結果，結尾加 `🤖 Generated with [Claude Code](https://claude.com/claude-code)`。
3.  **雙軌審核：**
    *   先請 Copilot 審查：`gh pr edit <PR#> --add-reviewer "@copilot"`，再以 `gh pr view <PR#> --json reviews,comments` 檢查是否完成。
    *   Copilot 回報額度耗盡、未回應或無法使用時，改用 `python -I Tools/agy_review.py <PR#> --post`（Antigravity CLI，`gemini-3.8-flash-high`，以子代理平行審查安全性、邊界條件、架構合規）。
4.  **修正與合併：** 審核意見僅供參考，自行判斷是否採納；修正推上同一分支後 `gh pr merge <PR#> --squash --delete-branch`，再 `git switch main`、`git pull`。
5.  **提煉更新知識庫：** 只把本次「新增的架構決策、新慣例、踩到的技術坑」寫進本檔，直接在 main commit 並 push。

其他慣例：
*   Commit 訊息用繁體中文，結尾加 `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。在 PowerShell 中先把訊息寫成檔案再 `git commit -F <file>`。
*   需要遊戲內驗證的項目，打包後交給使用者在測試機實測，`Player.log` 放進 `TestLog/` 再檢查。
*   雜事可交給 Antigravity CLI；呼叫 Gemini 時盡量讓它用子代理（`invoke_subagent`）平行處理。

---

## 設計模式

*   **逐類別套用 Harmony patch：** `RimTaiNameMod` 建構子對每個 `[HarmonyPatch]` 類別分別 `CreateClassProcessor(type).Patch()` 並 try/catch，一個失敗不影響其他。
*   **反射存取：** `NamePawnAccess` 在啟動時以 `AccessTools.FieldRefAccess` 建立委派（私有巢狀類別 `NameContext` 用 `AccessTools.Inner`），不使用 Publicizer。
*   **每個視窗的狀態：** `ConditionalWeakTable<Dialog_NamePawn, DialogState>`；`DialogStateRegistry.Drawing` 記錄目前正在繪製的視窗（IMGUI 單執行緒）。
*   **視窗邏輯分兩層：** 不需要遊戲型別的判斷放 `Pipeline/NameDialogSession` 並寫單元測試，包括要寫哪些欄位、晚到的結果能不能套用、什麼算玩家修正。`UI_Patches/DialogTranslation` 只負責讀寫 `NameContext`、顯示訊息、管理 `UiJob` 與視窗旗標。
*   **晚到的結果：** 請求開始時記下每欄「本機寫入後」的內容；結果只寫入未鎖定、且內容仍相同的欄位。「還原」會讓之後到的結果作廢，只進快取。視窗關閉後請求照常跑完（不 `Reset`），結果寫進記憶體快取，下次開窗時存檔。
*   **等待中暫停點外關閉：** 送出請求時把 `closeOnClickedOutside` 存起來並設為 false。之後在 Layout 事件看到 `Job.Running` 變成 false 就恢復，不依賴有沒有結果（`onError` 也失敗時，`Job` 不會有結果）。
*   **偵測「確定」：** 在 `DoWindowContents` Postfix 檢查 `!ReferenceEquals(pawn.Name, OriginalName) && !dialog.IsOpen`，並以旗標確保只學習一次。學習時讀 `NameTriple`；暱稱要用 `NickSet ? Nick : ""`，因為 `Nick` 未設定時會回傳名或姓。
*   **翻譯與生成共用一條流程：** `NameRequestPayload.Mode` 決定起點。翻譯從 `ResolveLocal` 開始，生成從 `PlanGeneration` 開始：生成時未鎖定的欄位全部待生成，不查特殊字形、快取與字典。兩者之後都經 `ResolveRemoteAsync` 與 `NameDialogSession`。用錯模式會丟 `ArgumentException`。`PromptBuilder.BuildBody` 依模式選擇提示，兩套提示共用規則檔的 1～5 條與【範例】。
*   **生成結果：**
    *   來源標為 `FieldSource.Generated`。
    *   經 `NameSanitizer` 時傳入的原文是 null，所以不允許任何拉丁字母。
    *   不寫入快取，也不算玩家修正，因為沒有英文原文可以當鍵。
*   **送給 Gemini 的小人資料只有 `PawnContext`：** 性別、背景故事、文化、異種族、年齡層。
    *   每項最多 64 字，截斷時不切斷代理對。
    *   未鎖定欄位的舊值不送出。
    *   新增欄位前要先更新 v3 §7.4 與設定頁的隱私說明。
*   **讓生成結果有變化：** 取樣參數已棄用，所以改用 `Seed` 產生外文名開頭字母的提示。`Seed` 用 `System.Random`，不用 `Verse.Rand`：UI 呼叫會改變遊戲的隨機序列。
*   **玩家看到的欄位清單：** `GenText.ToCommaList(useAnd: true)` 會使用語言檔的 `ToCommaListAnd`，例如「名和姓」，不要自己用頓號串接。
*   **寫入文字框：** 只在 `DoWindowContents` Prefix 且 `Event.current.type == EventType.Layout` 時寫入 `NameContext.current`，寫入前先 `UI.UnfocusCurrentTextField()`。
*   **插入工具列：** Transpiler 以 `CodeMatcher` 找 `rectAggregator.NewRow(17.5f)`，在前面插入 `ToolbarDrawer.Draw(this, ref rectAggregator)`；找不到時只停用工具列。
*   **設定檔類寫入：** 先寫 `<path>.tmp`，目標存在時 `File.Replace(temp, path, null)`、否則 `File.Move`，`finally` 刪除殘留的暫存檔。讀檔失敗時從空狀態開始，不讓 Mod 載入中斷。
*   **唯讀資料檔（字典）：** `Lazy<T>(…, ExecutionAndPublication)` 第一次查詢時載入，之後唯讀、可跨執行緒查詢。載入函式絕不能丟例外（`Lazy` 會記住例外，之後每次存取都丟），連空字串或非法路徑的 `ArgumentException`／`NotSupportedException` 都要接住，改成空資料加 `LoadError`。逐行解析時把只含空白的行、鍵、值都當成無效，否則會產生查不到的條目，或遮蔽後面重複的有效行。
*   **讀檔失敗要分兩種：** 內容損壞（`XmlException`）→ 改名為 `.corrupt` 後從空狀態開始；暫時讀不到（`IOException`、`UnauthorizedAccessException`，例如防毒鎖定）→ 保留原檔並標記，存檔前先重讀合併，仍讀不到就拒絕覆寫。否則玩家累積的資料會被新存檔蓋掉。
*   **自訂 XML 檔：** 一律 `XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })` 再 `XDocument.Load(reader)`。存在屬性裡的文字不得含 Tab／CR／LF（屬性正規化會把它們變成空白，讀回後鍵值對不上）。
*   **可測試的 HTTP 用戶端：** 正式建構子建立 `HttpClientHandler { AllowAutoRedirect = false }`；`internal` 建構子注入 `HttpMessageHandler`、逾時與重試延遲，測試用假 handler（延遲要尊重 `CancellationToken`，否則 HttpClient 逾時測不到）。
*   **UI 觸發的背景請求：** 一律用 `Core/UiJob<T>`：主執行緒 `Start(work, lease, onError)`，背景執行，`Reset()` 取消並丟棄晚到的結果（世代檢查與寫入結果在同一個 lock 內，否則 Reset 會被舊結果蓋回）。`onError` 本身失敗也要讓工作結束，否則 `Running` 永遠為 true、按鈕永久停用。記錄、存檔與 `Translate()` 都在主執行緒以 `TakeNewResult()` 判斷「新結果」後各做一次（`Verse.Log` 是遊戲 API）。
*   **Gemini 請求限制：** 所有請求（翻譯、測試連線）都先 `RimTaiNameMod.TryEnterGate` 取得 lease，結束時 Dispose。間隔一律用「已經過時間」（`now - lastStart`）計算，不要用 `lastStart + interval`：可避免溢位，系統時鐘倒退時也不會鎖死。
*   **受限的文字輸入：** 用 `Widgets.TextField(rect, text, maxLength, regex)`，超長或不符的輸入直接被拒絕，不要事後 `Substring` 截斷（可能切斷代理對）。
*   **給玩家或記錄的錯誤細節：** 先遮蔽金鑰、再截斷（Gemini 為 200 字）；截斷點落在高代理字元時往前退一格，不切斷代理對。錯誤 JSON 沒有 `message` 時改用原始回應內容。
*   **字典產生：** Python 工具鏈 `extract_vanilla_names.py` → `build_full_input.py` → `agy_translate.py` → `merge_dictionary.py`；人工修正寫在 `NameTable/translations/` 的 CSV，不直接改 TSV。
*   **字典校對的定案紀錄：**
    *   `review_corrections.csv` 放改過的譯名，優先序最高，修正官方譯名也寫這裡。
    *   `review_accepted.csv` 放「已檢查、保留原譯」的條目，並記下當時的譯名；之後譯名一變，該條就會重回 `review_queue.csv`。
    *   兩個工具比對條目時，一律用 `name_rules.entry_key`（Trim、NFC、小寫），讀 CSV 一律用 `read_rows`（略過空列）。
*   **大量校對的做法：** 我先逐筆看過；同時用 Antigravity 開一個 agy 呼叫，配 5 個 chunk 檔與子代理，讓 Gemini 獨立審一次（約 600 筆約 20 分鐘）。Gemini 的建議要逐筆裁決，Step 5 的 77 筆只採用約四成。最後列出修改清單請使用者確認。

---

## 踩坑紀錄

### RimWorld
*   對 `Assembly-CSharp.dll` 做反射時，會碰到 Unity 的靜態建構子會丟例外；`ReflectionOnlyLoadFrom` 需要先載入相依組件。只看中繼資料即可。
*   `BuildName()` 每次都 `new NameTriple`，所以用 `ReferenceEquals(pawn.Name, 開窗時的 Name)` 偵測「確定」。不要 patch `Pawn.Name` setter（可能被 inline；開局畫面每次按鍵都會重設名字）。
*   **創意工坊上傳（1.6 `Verse.Steam.Workshop`）：**
    *   `SetItemContent(RootDir)` 會上傳**整個 Mod 資料夾**，沒有任何排除。`Mods\RimTaiName` 若是指向整個專案的 junction，裡面有金鑰檔、`TestLog/`、原始碼，**絕不可從那裡上傳**，一律用發布 zip 解壓出的乾淨副本。
    *   標題每次上傳都從 `About.xml` 更新，說明只在第一次上傳時寫入；之後改說明要直接在 Steam 頁面編輯。
    *   上傳選單只在開發模式下出現。
    *   上傳確認視窗（`Dialog_ConfirmModUpload`）的「標記為翻譯」（`TagAsTranslation`）**不要勾**：`ModMetaData.GetWorkshopTags()` 勾選時回傳 `Translation`、否則回傳 `Mod`。`SetItemTags` 每次上傳都會整組覆寫標籤，所以勾了之後，項目會從「Mod」分類消失。這個分類是給語言包用的。
    *   遊戲把 ID 寫進 `About/PublishedFileId.txt`，更新同一個項目要靠它，所以要放進版本控制。打包會複製整個 `About`，這個檔案因此隨 zip 帶到測試機；少了它，上傳按鈕會變回「上傳」並建立**新的**項目。
    *   更新時遊戲自動把變更記錄填成「[Auto-generated text]: Update on <日期>.」，要到 Steam 頁面的「變更記錄」改成 `Docs/Workshop_ChangeNotes.txt` 的內容。每次更新都要把 `About.xml` 的 `modVersion` 加一。
*   改了 `packageId` 之後，`ModsConfig.xml` 裡的舊 ID 對不上，Mod 會被停用，要在 Mod 清單重新啟用。Mod 設定檔名取決於資料夾名稱，不受 `packageId` 影響。
*   開發模式**且**開啟上帝模式時（`DebugSettings.ShowDevGizmos` = `Prefs.DevMode && godMode`），任何小人的改名視窗都是新生兒版（三列可編輯、無頭銜、姓欄為「建議...」）；只開開發模式不會。
*   姓欄「建議」清單為空時，`MakeRow` 不畫任何按鈕；鎖頭必須 `NewCol(24f, HorizontalJustification.Right)`。
*   `CharacterCardUtility.ValidNameRegex` 擋 `·`、`・` 與 CJK 擴充 B 以後的字（代理對、長度算 2）。
*   Mod 設定檔名是 `Mod_<資料夾名>_<Mod 類別>.xml`：junction 開發版與 Workshop 版的設定不互通。
*   `Listing_Standard.TextEntry` 沒有長度上限參數，要用 `Widgets.TextField(rect, text, maxLength)`。
*   **`Verse.Listing` 會自動開新欄：** `GetRect` 在內容超過清單高度時把 `curX` 右移一欄（`NewColumnIfNeeded`），畫在可視範圍外，`CurHeight` 也變成新欄的高度。放在捲動區裡的 Listing 一定要設 `maxOneColumn = true`；否則以「上一幀 CurHeight」當捲動高度時，某一幀變高就會讓整頁永久塌陷（Step 1 實測：儲存金鑰後設定頁下半部消失）。
*   設定頁每個區塊各自 try/catch／finally：記錄一次例外，並還原 `GUI.color`、`Text.Font`、`Text.Anchor`；最外層 finally 一定要 `list.End()`、`Widgets.EndScrollView()`，否則 IMGUI 群組失衡會讓整個視窗異常。
*   Mono 的 `ProtectedData` 在 macOS／Linux 會靜默改用 ManagedProtection，不會丟例外。

### RimWorld 1.7（Waylith）
*   1.6 的 DLL 在 1.7 仍會載入（Mod 清單顯示「不相容的版本」），但 `UnityStubs` 少了一些 Unity 多載，要執行到才丟 `MissingMethodException`。1.0.1 就因此在打開設定頁時，金鑰區塊失敗（`GUI.PasswordField(Rect, string, char, int, GUIStyle)` 不存在，只有不帶長度上限的版本）。以 net10.0 建置才會在編譯時發現。
*   開發機訂閱了本 Mod 的創意工坊版本（packageId 為 `dreamover9183.rimtainame_steam`）。測試本機版之前，先確認 `Config\ModsConfig.xml` 啟用的是 `dreamover9183.rimtainame`；第一次 1.7 實測就誤載了創意工坊的 1.0.1。
*   1.7 的 DLL 會記錄參考的 `Assembly-CSharp` 版本，遊戲一更新，同一份原始碼建置出的雜湊就會變。比對發布檔的雜湊要在同一個遊戲版本下做。
*   log 每行開頭有時間與等級（`2026-12-18 17:10:51.412  INFO [Verse] [RimTaiName] …`），比對時用「含」，不要用「開頭」。
*   原版名字庫與背景故事改放在 `Assets.zip`，以 Zstandard（ZIP method 93）壓縮，Python 3.12 的 `zipfile` 讀不了，`extract_vanilla_names.py` 尚未支援 1.7。
*   Windows PowerShell 5.1 的 `ReflectionOnlyLoadFrom(...).GetReferencedAssemblies()` 能讀 net10 DLL 的參考清單，但無法解析型別。1.6 版的 DLL 則可以直接 `LoadFrom`，在 .NET Framework 上測純 C# 類別，例如 `DpapiNative` 與 `ProtectedData` 互通，不必開遊戲。

### Gemini Interactions API
*   `response_format` 是 `{"type":"text","mime_type":"application/json","schema":{…}}`，schema 不能直接放。
*   回應在 `steps[]`，要找 `type == "model_output"`（前面可能有 `thought`），且 `status == "completed"`。
*   錯誤 `code` 是 snake_case **字串**；`models.get` 等舊 API 是數字 code ＋ `status`。429 分 `quota_exceeded`（每日，不分大小寫比對）與 `rate_limit_exceeded`（每分鐘）。舊 API 的 `RESOURCE_EXHAUSTED` 兩種限制都會用，**不能**當成每日額度；只有訊息含 `PerDay`／`per day` 時才算。
*   2026-10-16 即時測試確認：`AQ.` 金鑰可用 `x-goog-api-key` 呼叫 Interactions；`response_format` 的 schema 會被遵守；錯誤金鑰回 401、未知模型回 404。
*   `temperature`／`top_p`／`top_k` 已棄用，未來模型會回 400；flash-lite 預設 `thinking_level = minimal`。
*   **模型過載（2026-10-21，`TestLog/bug1`）：** 免費層模型忙碌時多半是**變慢**而不是報錯。flash-lite 回一個字要 17.4 秒或 3.7 秒，偶爾 1 秒內回 503。Interactions 的 503 是 `service_unavailable`，訊息為「currently experiencing high demand」；舊 API 是 503 `UNAVAILABLE`。原本的 15 秒逾時因此讓所有請求都失敗，現在改為 60 秒。玩家回報「全部逾時、換金鑰也一樣」時依序檢查：
    1.  不帶金鑰的 `curl.exe -4 -X POST -d "{}" https://generativelanguage.googleapis.com/v1beta/interactions`，網路正常時會很快回 403。
    2.  跑即時測試，或用不設上限的腳本量實際延遲（金鑰只在程式內讀取）。
    3.  確認設定的模型代號；改回預設的 `gemini-3.5-flash-lite` 再比較。
*   **模型現況（2026-12-18，免費層實測）：** `gemini-3.5-flash` 已於 2026-10-08 停用，請求會轉給 `gemini-3.6-flash`。這兩個代號都回 200，但要 125～149 秒，超過 Mod 的 60 秒就算逾時；`gemini-3.8-flash` 直接回 503。只有 `gemini-3.5-flash-lite` 正常（即時測試 6 項約 10 秒）。即時測試跑出「全部 Timeout」時，先看是不是模型太慢。這些結果寫在設定頁的 `RimTaiName_Settings_ModelList` 與說明頁的「模型選擇」，模型有變動時要一起更新。

### 測試與審查流程
*   .NET 10 SDK 的 `dotnet test` 不再支援 VSTest：xunit.v3 必須搭配根目錄 `global.json` 的 `"test": {"runner": "Microsoft.Testing.Platform"}`，指令改為 `dotnet test --project <dir>`；測試專案不需要 `Microsoft.NET.Test.Sdk`、`xunit.runner.visualstudio`。
*   xUnit 分析器 xUnit1051（測試專案設 `TreatWarningsAsErrors`）：呼叫接受 `CancellationToken` 的方法時要傳 `TestContext.Current.CancellationToken`。
*   即時測試用 `Assert.SkipWhen`／`Assert.SkipUnless`（xunit.v3）在沒有金鑰時略過，並以 `[Trait("Category", "Live")]` 標記。
*   即時測試檢查金鑰是否外洩時，**不要**用 `Assert.Contains`／`DoesNotContain(key, …)`：失敗訊息會把真實金鑰印進測試輸出。改用 `Assert.True(!text.Contains(key), "key leaked …")`。
*   本帳號 Copilot 審查額度已用完（2026-10-21 仍是如此）：`gh pr edit --add-reviewer "@copilot"` 會立刻留下「reached their quota limit」的 review，此時直接走 `Tools/agy_review.py`（約 10～15 分鐘，建議背景執行）。
*   auto mode 會擋下 `gh pr merge`（2026-10-21，PR #21）：合併前先請使用者核准，或請使用者在 GitHub 上合併。
*   PowerShell 中 `gh ... --jq '<含空白與引號的運算式>'` 會被拆成多個參數；複雜查詢改用 Python 呼叫 `gh api` 再解析 JSON。
*   推送修正後立刻 `gh pr merge` 可能回報「Base branch was modified」；這是 GitHub 還在重算合併狀態，稍候重試即可，合併前確認 squash 內容含最新 commit。合併後用 `git diff <PR 最後的 commit> main` 確認沒有差異：PR #21 的 squash 只含第一個 commit，後面的 `PublishedFileId.txt`、版本號與文件直到 #22 才補進 main。
*   **比對發布檔：** `package_mod.ps1` 打包的是工作區的檔案，而 `core.autocrlf=true` 會讓 checkout 出的文字檔變成 CRLF，所以在不同工作區打包的 zip，文字檔可能只差換行字元（1.1.0 的 `LoadFolders.xml` 就是這樣）。DLL 直接比雜湊；文字檔要把換行正規化後再比。上傳時用實測過的那一份 zip。
*   驗證某個分支能單獨建置時，用暫存 worktree（`git worktree add --detach "D:\Claude Code\rtn_verify_<名稱>" <branch>`），避免工作區中下一個單元的未追蹤檔案混入，用完 `git worktree remove --force`。**不要放在 `%TEMP%`**：Windows 應用程式控制原則（Smart App Control）會擋下暫存資料夾中新建的測試 DLL（`FileLoadException 0x800711C7`），結果顯示「總計 0」，看起來像通過。
*   **疊在別的 PR 分支上的 PR：** 基底 PR 以 `gh pr merge --delete-branch` 合併後，GitHub 會直接**關閉**依賴它的 PR，不會自動改以 main 為基底（#15 因此被關閉，改開 #16）。做法：合併基底 PR **之前**先 `gh pr edit <依賴的PR> --base main`，或等基底 PR 合併後才開下一個 PR。rebase 時用 `git rebase --onto main <舊基底 commit> <分支>`，只搬自己的 commit。
*   多個 PR 平行審查時，切換分支會讓「已提交在別的分支」的檔案從工作區消失；回頭修前一個 PR 前，先 `git stash push --include-untracked -- <後續單元的路徑>`，修完、合併後再 `git stash pop`。
*   **測試機回傳的 log：** 遊戲每次啟動都會把上一場的記錄改名為 `Player-prev.log`，要的是**關閉遊戲後**的 `Player.log`。收到後先和前一次的檔案比對雜湊，確認不是同一份。驗證「學習修正」時，快取檔裡 `origin="user"` 的項目就是直接證據，只有按下確定才會寫入。
*   給使用者的遊戲內測試步驟若要「內建字典命中」，名字先查真實字典（`Dictionary/BaseNames_zhTW.tsv`，格式 `namespace\tkey\tzh_tw`）：單元測試的假字典有 Gisele，真實字典沒有。
*   設定頁按鈕在請求進行中會停用，連點不會送出第二次，也不會顯示請求限制的拒絕訊息；要在遊戲內看到拒絕訊息，得在上一個請求開始後的最短間隔（預設 3 秒）內，按**另一個**會送請求的按鈕，或等同一個按鈕恢復後立刻再按。
*   本 session 的工具不允許 `Remove-Item Env:<名稱>`（會被誤判成刪除路徑）；清除環境變數用 `$env:<名稱> = $null`。

### PowerShell 5.1 腳本
*   路徑一律 `-LiteralPath`（或直接用 .NET API）：`-Path` 會把 `[`、`]` 當萬用字元，`[Modding]` 這類資料夾會被當成不存在。`New-Item -Path` 改用 `[System.IO.Directory]::CreateDirectory`。
*   `Compress-Archive` 遇方括號路徑會失敗；`ZipFile.CreateFromDirectory` 在 .NET Framework 會寫入 `\` 分隔符。改用 `ZipFile.Open(..., Create)` ＋ `ZipFileExtensions.CreateEntryFromFile`，項目名稱自行換成 `/`。
*   `Get-ChildItem` 預設略過隱藏檔；做安全掃描時一定要加 `-Force`。
*   `Join-Path` 不會處理已是絕對路徑的子路徑；把參數轉成絕對路徑要用 `[System.IO.Path]::GetFullPath([System.IO.Path]::Combine((Get-Location).ProviderPath, $p))`。
*   腳本檔維持 ASCII（註解用英文），避免 PowerShell 5.1 把無 BOM 的 UTF-8 當成 ANSI 讀取。
*   PowerShell 5.1 呼叫外部程式時會**丟掉空字串參數**（`-X ''` 變成缺少參數值），測試「空值」要用空白字串。
*   掃描可能很大的檔案（`Player.log` 可達數百 MB）要分塊串流讀取，區塊間保留重疊以免漏掉跨邊界的樣式，並只解碼實際讀到的位元組；開檔用 `FileShare.ReadWrite | Delete`，不妨礙遊戲寫入與輪替 log。
*   給使用者手動執行的單行指令容易在 cmd 執行或碰到資料夾而報錯；需要可靠結果時改成附自我測試的腳本。

### 翻譯管線
*   順序（v3 §6.1）：鎖定／空白／已含中文 → 特殊字形 → 暱稱別名 → 個人快取 → 字典 → Pending（Gemini）。每個本機命中都以實際原文經 `NameSanitizer.Sanitize`，不通過就往下一層。
*   **學習玩家修正：** 只有模組寫入、來源為個人快取、字典或 Gemini 的譯名，被玩家改成**別的中文**才算修正。特殊字形不學（它在查快取之前就套用，學了也用不到），別名不學（只是複製別的欄位），從新生兒「建議...」選的姓也不算。
*   判斷「欄位被換成英文名」時，只看是否出現 U+2E80 以下的字母，而且要排除 `ModifierLetter`：注音聲調 ˇ ˊ ˋ 屬於這一類，`char.IsLetter` 也會回傳 true。空字串或只有注音符號時都不能算，否則玩家全選刪除後重打中文，修正就學不到。
*   暱稱別名：暱稱等於**目前**的名／姓，或等於**開窗時**的名／姓且該欄**已經是中文**，才算別名。玩家把名字重骰成另一個英文名時，舊暱稱就成了獨立外號，不能被新名字的譯名覆寫。名字比對一律用 `NameKey.Normalize`。
*   別名暱稱不送 Gemini，等對應欄位的結果出來再填；對應欄位沒有中文就保持不動。送出的 `LlmRequest.NickSource` 依本次解析結果決定，不沿用開窗時的值。
*   `ResolveRemoteAsync` 只信任 Wanted 欄位的回傳值；鎖定或已解析的欄位即使模型回了值也忽略。用戶端例外 → 失敗；非呼叫端要求的 `OperationCanceledException` → Timeout；呼叫端取消 → 往外丟。

### 名字規則（C# 與 Python 雙實作）
*   規則同時存在於 `Tools/name_rules.py`（字典產生）與 `Pipeline/`（遊戲內），任何一邊改了都要同步另一邊並重跑 fixture。中文字元範圍兩邊都是 U+3400–U+4DBF、U+4E00–U+9FFF（不含中間的易經卦符）。
*   **翻譯規則單一來源：** `Prompts/NameRules_zhTW.txt` 放共用的【規則】1～5 與【範例】（LF、隨 Mod 打包）。`Tools/name_rules.py` 與 `Llm/PromptBuilder` 各自加上開頭、輸入欄位說明與第 6 條。改 Python 那邊時，要確認 `TRANSLATION_RULES` 只在預期處改變，因為它決定離線字典怎麼翻。
*   兩種語言讀同一個文字檔時，Python 用 `encoding='utf-8-sig'`、C# 去掉開頭 `﻿`，並把 `\r\n` 與單獨的 `\r` 都正規化成 `\n`，否則 BOM 或換行差異會讓兩邊組出不同的提示。
*   `NameSanitizer.Check` 只對應 Python 的三種「不合格」；`Sanitize` 是寫入前的清理（去標點符號、檢查遊戲 regex），所有來源的譯名都要經過它。
*   .NET 正規表示式的 `$` 會匹配結尾換行之前的位置，要求整串時用 `\z`。
*   `string.Normalize` 遇到孤立代理字元會丟 `ArgumentException`；一律經 `TextNormalization.Normalize`。

*   **小人背景的 API（1.6）：**
    *   `pawn.genes.Xenotype` 未設定時會回傳 Baseliner；自訂異種族要看 `UniqueXenotype` 與 `xenotypeName`。
    *   `pawn.Ideo` 在沒有意識形態時是 null。
    *   兒童的 `story.Adulthood` 是 null。
    *   `pawn.DevelopmentalStage` 是旗標列舉。

### C#／Mono 相容
*   字串解析器在呼叫 `string.CompareOrdinal(a, i, b, j, len)` 前先檢查剩餘長度：.NET 10 會自動截短比較，Mono 可能直接丟 `ArgumentOutOfRangeException`，測試抓不到差異。

### 工具與環境
*   `agy` 逾時時仍回傳 SUCCESS，但回應是空的；要檢查 `structured_output` 是否存在。
*   `agy -p` 的提示放在命令列參數，Windows 上限約 32,767 字；大量內容改寫成檔案讓代理自己讀。
*   `python -I` 會忽略 `PYTHONIOENCODING`，而主控台是 cp950：腳本內要 `sys.stdout.reconfigure(encoding='utf-8')`。
*   PowerShell 的 here-string 無法以 `git commit -F -` 從 stdin 傳入；先寫成檔案。
*   PowerShell 5.1 對原生程式的 stderr 重新導向會產生 `NativeCommandError` 並讓 `$?` 變 false，即使程式回傳 0。
*   `*.tsv` 由 `.gitattributes` 固定為 LF（遊戲端解析器與 `merge_dictionary.py` 都用 LF）。
*   會產生「待編輯檔案」的工具（例如 `review_sheet.py export`）不可直接覆寫既有的檔案，因為裡面可能有還沒套用的決定，要加 `--force` 才能重來。Step 5 曾因此蓋掉一份已套用的校對表。
*   字典暱稱撞名（不同原文譯成同一個詞，例如 Smother 與 Choke 都是「窒息」）只是提示，見 `nick_collisions.csv`。使用者指定的譯名照用，回報時提一句即可。
