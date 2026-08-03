using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using TMPro;
using Sirenix.OdinInspector;
using Sirenix.OdinInspector.Editor;
using Sirenix.Utilities.Editor;

namespace Lanhu
{
    // ═══════════════════════════════════════════
    // Auto wire-up: hooks generated UI code onto Prefab after domain reload
    // ═══════════════════════════════════════════


    /// <summary>
    /// 全局配置：在使用本工具前按项目需求修改这些静态属性。
    /// </summary>
    public static class LanhuImporterConfig
    {
        /// <summary>程序集名，用于域名重载后查找生成的 UI 脚本类型。设为 null 则扫描所有已加载程序集。</summary>
        public static string UIViewAssemblyName = "Assembly-CSharp";

        /// <summary>UI 视图命名空间模板。{0}=category后缀（如 "MainView"、"Battle"）</summary>
        public static string UIViewNamespaceTemplate = "UI.View.{0}";

        /// <summary>UI 脚本输出目录模板。{0}=category后缀, {1}=viewName</summary>
        public static string UIScriptOutputDirTemplate = "Assets/Scripts/UI/{0}/{1}";

        /// <summary>UI Prefab 输出目录模板。{0}=category</summary>
        public static string UIPrefabOutputDirTemplate = "Assets/Prefabs/UI/{0}";

        /// <summary>代码生成中使用的基类完全限定名（含命名空间）。设为 null 则生成裸 MonoBehaviour。</summary>
        public static string CodeGenBaseClass = null;

        /// <summary>代码生成中基类所需的额外 using 语句。每项一行完整的 "using Xxx;"。</summary>
        public static string[] CodeGenExtraUsings = new string[0];

        /// <summary>代码生成中类特性行模板。{0}=prefabPath。设为 null 则不生成特性。</summary>
        public static string CodeGenClassAttributeTemplate = null;

        /// <summary>代码生成中 OnInit 回调的方法名。设为 null 则不生成回调。</summary>
        public static string CodeGenOnInitMethodName = "Start";

        /// <summary>代码生成中 OnDestroy 回调的方法名。设为 null 则不生成回调。</summary>
        public static string CodeGenOnDestroyMethodName = "OnDestroy";
    }
    [Serializable]
    public class PendingWireUp
    {
        public string viewName;
        public string category;
        public string prefabPath;
    }

    [InitializeOnLoad]
    public static class LanhuWireUpHook
    {
        static LanhuWireUpHook()
        {
            EditorApplication.delayCall += CheckPendingWireUp;
        }

        static void CheckPendingWireUp()
        {
            var json = EditorPrefs.GetString("LanhuImporter_PendingWireUp", "");
            if (string.IsNullOrEmpty(json)) return;
            EditorPrefs.DeleteKey("LanhuImporter_PendingWireUp");
            var pend = JsonUtility.FromJson<PendingWireUp>(json);
            if (pend == null || string.IsNullOrEmpty(pend.viewName) || string.IsNullOrEmpty(pend.prefabPath)) return;
            ExecuteWireUp(pend);
        }

        static void ExecuteWireUp(PendingWireUp pend)
        {
            var nsSuffix = pend.category == "Main" ? "MainView" : pend.category;`r`n            var ns = string.Format(LanhuImporterConfig.UIViewNamespaceTemplate, nsSuffix);
            var typeName = $"{ns}.{pend.viewName}";
            var assembly = string.IsNullOrEmpty(LanhuImporterConfig.UIViewAssemblyName) ? null : System.Reflection.Assembly.Load(LanhuImporterConfig.UIViewAssemblyName);
            var type = assembly?.GetType(typeName);
            if (type == null) { Debug.LogError($"[蓝湖AI] 找不到 {typeName}"); return; }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(pend.prefabPath);
            if (prefab == null) { Debug.LogError($"[蓝湖AI] Prefab 未找到: {pend.prefabPath}"); return; }
            if (prefab.GetComponent(type) != null) { Debug.Log($"[蓝湖AI] {pend.viewName} 已挂载，跳过"); return; }

            using (var scope = new PrefabUtility.EditPrefabContentsScope(pend.prefabPath))
            {
                var root = scope.prefabContentsRoot;
                var added = root.AddComponent(type);
                var addedSo = new SerializedObject(added);
                var childMap = BuildSanitizedChildMap(root.transform);
                var prop = addedSo.GetIterator();
                var madeChanges = false;
                while (prop.NextVisible(true))
                {
                    if (prop.propertyType != SerializedPropertyType.ObjectReference) continue;
                    if (!childMap.TryGetValue(prop.name, out var matched)) continue;
                    prop.objectReferenceValue = matched.gameObject;
                    madeChanges = true;
                }
                if (madeChanges) { addedSo.ApplyModifiedProperties(); Debug.Log($"[蓝湖AI] {pend.viewName} 已挂载并连线"); }
            }
            AssetDatabase.SaveAssets();
        }

        static Dictionary<string, Transform> BuildSanitizedChildMap(Transform root)
        {
            var map = new Dictionary<string, Transform>();
            var usedNames = new HashSet<string>();
            BuildSanitizedChildMapRecursive(root, map, usedNames);
            return map;
        }

        static void BuildSanitizedChildMapRecursive(Transform trans,
            Dictionary<string, Transform> map, HashSet<string> usedNames)
        {
            foreach (Transform child in trans)
            {
                var name = SanitizeFieldNameForMatch(child.name);
                bool hasComponent = child.GetComponent<Button>() != null
                    || child.GetComponent<Image>() != null
                    || child.GetComponent<TMPro.TextMeshProUGUI>() != null;
                if (!string.IsNullOrEmpty(name) && hasComponent)
                {
                    int dedupe = 1; var dName = name;
                    while (!usedNames.Add(dName)) dName = $"{name}{++dedupe}";
                    map[dName] = child;
                }
                BuildSanitizedChildMapRecursive(child, map, usedNames);
            }
        }

        static string SanitizeFieldNameForMatch(string layerName)
        {
            if (string.IsNullOrEmpty(layerName)) return null;
            var clean = Regex.Replace(layerName, @"[^a-zA-Z0-9_]", "");
            if (string.IsNullOrEmpty(clean)) return null;
            clean = clean.Trim('_');
            if (string.IsNullOrEmpty(clean)) return null;
            if (!Regex.IsMatch(clean, @"[a-zA-Z]")) return null;
            if (char.IsDigit(clean[0])) clean = "n" + clean;
            var parts = clean.Split('_');
            var sb = new StringBuilder();
            foreach (var p in parts)
            {
                if (string.IsNullOrEmpty(p)) continue;
                sb.Append(char.ToUpper(p[0]));
                if (p.Length > 1) sb.Append(p.Substring(1));
            }
            var result = sb.ToString();
            return string.IsNullOrEmpty(result) ? null : result;
        }
    }

    public class LanhuImporter : EditorWindow
    {
        #region Fields & Constants

        ImportMode importMode;
        string jsonUrl = "";
        string jsonFilePath = "";

        float scaleFactor = 1;
        float targetWidth = 1920;
        bool useTargetWidth = false;

        List<string> publicModulePaths = new();
        string currentModulePath = "";
        List<string> fontDirPaths = new();
        List<string> externalUIDirPaths = new();
        string spriteOutputSuffix = "";
        string imageCacheDirPath = "Assets/LanhuTempImages";

        // 命名->组件绑定配置(可空,为空时不挂载任何自定义脚本)
        LanhuComponentBindingConfig componentBindingConfig;

        // Odin reorderable list trees
        PropertyTree publicModuleTree;
        PropertyTree fontDirTree;
        PropertyTree externalUITree;

        string lanhuSession = "";
        string lanhuUserToken = "";
        string lanhuCookie => string.IsNullOrEmpty(lanhuSession) && string.IsNullOrEmpty(lanhuUserToken)
            ? ""
            : $"session={lanhuSession};user_token={lanhuUserToken}";
        string projectId = "";
        string imageId = "";
        string teamId = "";
        List<LanhuImageItem> projectImages = new();
        string selectedImageId = "";
        string selectedImageName = "";
        string imageSearchFilter = "";
        Vector2 imageListScrollPos;
        int selectedTab;
        int sortColumn;
        bool sortAscending = true;

        static readonly string[] TabLabels = { "转换设置", "路径配置" };

        static readonly Color ColorDataSource = new(0.22f, 0.50f, 0.82f);
        static readonly Color ColorScale = new(0.30f, 0.65f, 0.35f);
        static readonly Color ColorModule = new(0.82f, 0.52f, 0.18f);
        static readonly Color ColorFont = new(0.58f, 0.38f, 0.78f);
        static readonly Color ColorExternalUI = new(0.20f, 0.62f, 0.62f);

        const string PublicModulesPrefsKey = "LanhuImporter_PublicModules";
        const string FontDirsPrefsKey = "LanhuImporter_FontDirs";
        const string SessionPrefsKey = "LanhuImporter_Session";
        const string UserTokenPrefsKey = "LanhuImporter_UserToken";
        const string ExternalUIDirPrefsKey = "LanhuImporter_ExternalUIDir";
        const string SpriteOutputPrefsKey = "LanhuImporter_SpriteOutput";
        const string ImageCacheDirPrefsKey = "LanhuImporter_ImageCacheDir";
        const string BindingConfigPrefsKey = "LanhuImporter_BindingConfig";
        const string SplitRatioPrefsKey = "LanhuImporter_SplitRatio";

        // 预览图相关
        Dictionary<string, Texture2D> previewCache = new();
        UnityWebRequest previewRequest;
        string previewRequestImageId;
        bool previewLoading;

        // 列表/预览 分隔比例(0~1,列表占比),可拖动分隔条调整;高度按窗口自适应
        float splitRatio = 0.45f;
        bool isDraggingSplitter;
        float cachedListTopY; // 列表区顶部Y坐标(Repaint时更新)

        // 协程支持(用栈支持嵌套协程)
        readonly System.Collections.Generic.Stack<System.Collections.IEnumerator> _coroutineStack = new();

        // 调试: 是否把原始board JSON保存到项目目录(排查字段结构用)
        static bool DumpBoardJson = false;

        #endregion

        #region Editor Window Lifecycle

        [MenuItem("Tools/蓝湖/转换器窗口", priority = 9999)]
        public static void ShowWindow()
        {
            var window = GetWindow<LanhuImporter>("蓝湖转换");
            window.minSize = new Vector2(450, 620);
            window.Show();
        }

        [MenuItem("Tools/蓝湖/AI管线执行", priority = 10000)]
        public static void RunAIPipeline()
        {
            var session = EditorPrefs.GetString(SessionPrefsKey, "");
            var userToken = EditorPrefs.GetString(UserTokenPrefsKey, "");
            var lastUrl = EditorPrefs.GetString("LanhuImporter_LastURL", "");
            var selectedImageId = EditorPrefs.GetString("LanhuImporter_SelectedImageId", "");
            var selectedImageName = EditorPrefs.GetString("LanhuImporter_SelectedImageName", "");
            var viewName = EditorPrefs.GetString("LanhuImporter_ViewName", "");
            var category = EditorPrefs.GetString("LanhuImporter_Category", "Main");

            if (string.IsNullOrEmpty(session) && string.IsNullOrEmpty(userToken))
            {
                Debug.LogError("[蓝湖管线] Cookie 未配置，请先在转换器窗口中保存 Cookie");
                return;
            }
            if (string.IsNullOrEmpty(lastUrl))
            {
                Debug.LogError("[蓝湖管线] URL 未配置，请先在转换器窗口中输入蓝湖 URL");
                return;
            }
            if (string.IsNullOrEmpty(selectedImageId))
            {
                Debug.LogError("[蓝湖管线] 未选择界面，请在转换器窗口中点击选中目标界面");
                return;
            }
            if (string.IsNullOrEmpty(viewName))
            {
                viewName = DeriveViewName(selectedImageName);
                if (string.IsNullOrEmpty(viewName))
                {
                    Debug.LogError($"[蓝湖管线] 无法从 \"{selectedImageName}\" 自动推导英文 ViewName。\n" +
                                   "请在 BlueprintDesignName 中包含英文标识（如 \"商店_Shop\"），或手动设置 EditorPrefs: LanhuImporter_ViewName");
                    return;
                }
                Debug.Log($"[蓝湖管线] 自动推导 ViewName: {viewName}");
            }

            var cookie = $"session={session};user_token={userToken}";

            // 0. 清理场景中旧的 [Generated] 节点
            var canvas = GameObject.Find("Canvas");
            if (canvas != null)
            {
                for (int i = canvas.transform.childCount - 1; i >= 0; i--)
                {
                    var child = canvas.transform.GetChild(i);
                    if (child.name.StartsWith("[Generated]"))
                        DestroyImmediate(child.gameObject);
                }
            }

            // 1. 拉取设计稿 JSON
            Debug.Log($"[蓝湖管线] 正在拉取设计稿: {selectedImageName} (id={selectedImageId})...");
            var json = LanhuDataAPI.FetchDesignJson(lastUrl, cookie, selectedImageId);
            if (string.IsNullOrEmpty(json))
            {
                Debug.LogError("[蓝湖管线] 拉取设计稿失败");
                return;
            }

            // 2. 解析图层树并输出
            var tree = LanhuDataAPI.GetLayerTreeText(json);
            Debug.Log(tree);

            // 3. 创建 UI 层级
            var result = LanhuPipeline.CreateUIFromDesignJson(json);
            if (!result.Success)
            {
                Debug.LogError($"[蓝湖管线] 创建失败: {result.Error}");
                return;
            }

            // 4. 后处理
            BatchOptimizeTransforms(result.RootObject);

            var configGuid = EditorPrefs.GetString("LanhuImporter_BindingConfig", "");
            if (!string.IsNullOrEmpty(configGuid))
            {
                var configPath = AssetDatabase.GUIDToAssetPath(configGuid);
                var config = AssetDatabase.LoadAssetAtPath<LanhuComponentBindingConfig>(configPath);
                if (config != null) ApplyMissingBindings(result.RootObject, config);
            }

            // 5. 生成 UI 代码
            var codeResult = LanhuPipeline.GenerateUICode(viewName, category, result.RootObject);

            // 6. 保存 Prefab（使用代码生成中确定的路径）
            var prefabPath = codeResult.Success ? codeResult.PrefabPath
                : string.Format(LanhuImporterConfig.UIPrefabOutputDirTemplate, category) + "/" + viewName + ".prefab";
            SaveUIPrefabAtPath(result.RootObject, prefabPath);
            EditorUtility.SetDirty(result.RootObject);
            AssetDatabase.SaveAssets();

            // 7. 等待编译完成后自动挂脚本并连线（通过 EditorPrefs 跨域重载持久化）
            if (codeResult.Success)
            {
                var pend = new PendingWireUp { viewName = viewName, category = category, prefabPath = prefabPath };
                EditorPrefs.SetString("LanhuImporter_PendingWireUp", JsonUtility.ToJson(pend));
            }

            Debug.Log($"=== AI 管线完成 ===\n" +
                     $"设计: {result.Summary.RootName} ({result.Summary.FormatVersion})\n" +
                     $"画布: {result.Summary.Width}x{result.Summary.Height}\n" +
                     $"节点: {result.CreatedNodes} (Image:{result.ImageNodes} Text:{result.TextNodes})\n" +
                     $"视图名: {viewName} 分类: {category}\n" +
                     $"Prefab: {prefabPath}\n" +
                     $"脚本: {(codeResult.Success ? codeResult.ScriptPath : "未生成")}");
        }

        static string DeriveViewName(string chineseName)
        {
            if (string.IsNullOrEmpty(chineseName)) return null;
            // 去除"拆分"后缀（设计稿中有切图的标记）
            var cleaned = chineseName.Replace("_拆分", "").Replace("拆分", "");
            // 提取英文/数字作为基础名（如 "充值界面_Recharge" → "Recharge"）
            var ascii = Regex.Replace(cleaned, @"[^a-zA-Z0-9]", "");
            if (!string.IsNullOrEmpty(ascii))
                return ascii + "View";
            // 纯中文，无法自动推导
            return null;
        }

        static string SaveUIPrefabAtPath(GameObject root, string prefabPath)
        {
            if (root == null) return null;
            prefabPath = AssetDatabase.GenerateUniqueAssetPath(prefabPath);
            var fullDir = System.IO.Path.Combine(Application.dataPath,
                prefabPath.StartsWith("Assets/") ? prefabPath.Substring("Assets/".Length) : prefabPath);
            var dir = System.IO.Path.GetDirectoryName(fullDir);
            if (!System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Debug.Log($"[蓝湖AI] Prefab 已保存: {prefabPath}", root);
            return prefabPath;
        }

        void OnEnable()
        {
            var saved = EditorPrefs.GetString(PublicModulesPrefsKey, "");
            publicModulePaths.Clear();
            if (!string.IsNullOrEmpty(saved))
                publicModulePaths.AddRange(saved.Split('|', StringSplitOptions.RemoveEmptyEntries));

            var savedFonts = EditorPrefs.GetString(FontDirsPrefsKey, "");
            fontDirPaths.Clear();
            if (!string.IsNullOrEmpty(savedFonts))
                fontDirPaths.AddRange(savedFonts.Split('|', StringSplitOptions.RemoveEmptyEntries));

            lanhuSession = EditorPrefs.GetString(SessionPrefsKey, "");
            lanhuUserToken = EditorPrefs.GetString(UserTokenPrefsKey, "");

            var savedExternal = EditorPrefs.GetString(ExternalUIDirPrefsKey, "");
            externalUIDirPaths.Clear();
            if (!string.IsNullOrEmpty(savedExternal))
                externalUIDirPaths.AddRange(savedExternal.Split('|', StringSplitOptions.RemoveEmptyEntries));

            spriteOutputSuffix = EditorPrefs.GetString(SpriteOutputPrefsKey, "");
            imageCacheDirPath = EditorPrefs.GetString(ImageCacheDirPrefsKey, "Assets/LanhuTempImages");

            var bindingGuid = EditorPrefs.GetString(BindingConfigPrefsKey, "");
            if (!string.IsNullOrEmpty(bindingGuid))
            {
                var bindingPath = AssetDatabase.GUIDToAssetPath(bindingGuid);
                if (!string.IsNullOrEmpty(bindingPath))
                    componentBindingConfig = AssetDatabase.LoadAssetAtPath<LanhuComponentBindingConfig>(bindingPath);
            }

            splitRatio = EditorPrefs.GetFloat(SplitRatioPrefsKey, 0.45f);

            publicModuleTree = CreatePathListTree(publicModulePaths, SavePublicModules);
            fontDirTree = CreatePathListTree(fontDirPaths, SaveFontDirs);
            externalUITree = CreatePathListTree(externalUIDirPaths, SaveExternalUIDirs);
        }

        void OnDisable()
        {
            // 持久化当前 URL 和选中界面
            if (!string.IsNullOrEmpty(jsonUrl))
                EditorPrefs.SetString("LanhuImporter_LastURL", jsonUrl);
            if (!string.IsNullOrEmpty(selectedImageId))
            {
                EditorPrefs.SetString("LanhuImporter_SelectedImageId", selectedImageId);
                EditorPrefs.SetString("LanhuImporter_SelectedImageName", selectedImageName);
            }

            publicModuleTree?.Dispose();
            fontDirTree?.Dispose();
            externalUITree?.Dispose();

            // 清理预览图缓存
            foreach (var tex in previewCache.Values)
                if (tex != null) DestroyImmediate(tex);
            previewCache.Clear();
            previewRequest?.Dispose();
            previewRequest = null;
            EditorApplication.update -= PollPreviewDownload;
            
            // 清理协程
            EditorApplication.update -= UpdateCoroutine;
            _coroutineStack.Clear();
        }

        #endregion

        #region GUI Drawing

        void OnGUI()
        {
            EditorGUILayout.Space(4);

            selectedTab = GUILayout.Toolbar(selectedTab, TabLabels, GUILayout.Height(26));
            EditorGUILayout.Space(6);

            if (selectedTab == 0)
            {
                DrawDataSourceSection();
                EditorGUILayout.Space(6);
                DrawModuleSection();
                EditorGUILayout.Space(4);
                DrawActionButton();
            }
            else
            {
                DrawScaleSection();
                EditorGUILayout.Space(6);
                DrawPublicModulesSection();
                EditorGUILayout.Space(6);
                DrawFontSection();
                EditorGUILayout.Space(6);
                DrawExternalUISection();
            }

            EditorGUILayout.Space(4);
        }

        static void DrawSectionHeader(string title, Color color)
        {
            var rect = EditorGUILayout.GetControlRect(false, 22);
            EditorGUI.DrawRect(rect, color);
            var style = new GUIStyle(EditorStyles.boldLabel)
            {
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = Color.white },
                fontSize = 12,
                padding = new RectOffset(8, 0, 0, 0)
            };
            GUI.Label(rect, title, style);
        }

        class PathListWrapper
        {
            [ListDrawerSettings(DraggableItems = true, HideAddButton = true, ShowFoldout = true, ShowItemCount = false)]
            [HideLabel]
            public List<string> Paths;
        }

        PropertyTree CreatePathListTree(List<string> paths, Action saveAction)
        {
            var tree = PropertyTree.Create(new PathListWrapper { Paths = paths });
            tree.OnPropertyValueChanged += (_, _) => saveAction();
            return tree;
        }

        void DrawDataSourceSection()
        {
            SirenixEditorGUI.BeginBox();
            DrawSectionHeader("数据源设置", ColorDataSource);
            EditorGUILayout.Space(4);

            importMode = (ImportMode)EditorGUILayout.EnumPopup("导入模式", importMode);

            if (importMode == ImportMode.JsonUrl)
            {
                EditorGUILayout.Space(2);
                jsonUrl = EditorGUILayout.TextField("蓝湖 URL", jsonUrl);

                EditorGUILayout.BeginHorizontal();
                lanhuSession = EditorGUILayout.PasswordField("session", lanhuSession);
                lanhuUserToken = EditorGUILayout.PasswordField("user_token", lanhuUserToken);
                if (GUILayout.Button("保存", GUILayout.Width(40)))
                {
                    EditorPrefs.SetString(SessionPrefsKey, lanhuSession);
                    EditorPrefs.SetString(UserTokenPrefsKey, lanhuUserToken);
                }
                EditorGUILayout.EndHorizontal();

                var isDirectJson = jsonUrl.Contains("SketchJSONURL");
                if (!isDirectJson)
                {
                    EditorGUILayout.Space(4);
                    var oldBg = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(0.6f, 0.8f, 1f);
                    if (GUILayout.Button("获取项目界面列表并选中目标界面"))
                        FetchProjectInfo();
                    GUI.backgroundColor = oldBg;

                    // 界面列表 + 界面预览 并排显示(中间可拖动分隔条,高度随窗口自适应)
                    DrawListAndPreviewSplit();
                }
            }
            else
            {
                EditorGUILayout.Space(2);
                EditorGUILayout.BeginHorizontal();
                jsonFilePath = EditorGUILayout.TextField("JSON 文件", jsonFilePath);
                if (GUILayout.Button("浏览", GUILayout.Width(50)))
                {
                    var path = EditorUtility.OpenFilePanel("选择 JSON 文件", "", "");
                    if (!string.IsNullOrEmpty(path)) jsonFilePath = path;
                }
                EditorGUILayout.EndHorizontal();
            }

            SirenixEditorGUI.EndBox();
        }

        void DrawImageListPanel(float panelWidth, float panelHeight)
        {
            const float timeColWidth = 90f;
            const float sliceColWidth = 50f;

            EditorGUILayout.BeginVertical(GUILayout.Width(panelWidth), GUILayout.Height(panelHeight));
            SirenixEditorGUI.BeginBox();
            GUILayout.Label($"界面列表 ({projectImages.Count})", EditorStyles.boldLabel);
            imageSearchFilter = SirenixEditorGUI.ToolbarSearchField(imageSearchFilter);

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            DrawSortColumnHeader("名称", 0);
            DrawSortColumnHeader("切图", 3, sliceColWidth);
            DrawSortColumnHeader("创建时间", 1, timeColWidth);
            DrawSortColumnHeader("更新时间", 2, timeColWidth);
            EditorGUILayout.EndHorizontal();

            imageListScrollPos = EditorGUILayout.BeginScrollView(imageListScrollPos, GUILayout.ExpandHeight(true));
            foreach (var img in projectImages)
            {
                if (!string.IsNullOrEmpty(imageSearchFilter) &&
                    img.name.IndexOf(imageSearchFilter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var selected = selectedImageId == img.id;
                var rect = EditorGUILayout.GetControlRect(false, 20);
                var nameWidth = rect.width - timeColWidth * 2 - sliceColWidth;
                if (nameWidth < 60f) nameWidth = 60f;

                if (selected)
                    EditorGUI.DrawRect(rect, new Color(0.24f, 0.48f, 0.78f, 0.3f));

                if (selected)
                    GUI.Label(new Rect(rect.x, rect.y, 16, rect.height), "►");

                var nameRect = new Rect(rect.x + 16, rect.y, nameWidth - 16, rect.height);
                if (GUI.Button(nameRect, img.name, selected ? EditorStyles.boldLabel : EditorStyles.label))
                {
                    SelectImage(img);
                }

                // 切图数量列
                var sliceCountText = img.sliceCount >= 0 ? img.sliceCount.ToString() : "-";
                var sliceStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
                if (GUI.Button(new Rect(rect.x + nameWidth, rect.y, sliceColWidth, rect.height),
                    sliceCountText, sliceStyle))
                {
                    SelectImage(img);
                }

                if (GUI.Button(new Rect(rect.x + nameWidth + sliceColWidth, rect.y, timeColWidth, rect.height),
                    FormatBeijingTime(img.create_time), EditorStyles.miniLabel))
                {
                    SelectImage(img);
                }

                if (GUI.Button(new Rect(rect.x + nameWidth + sliceColWidth + timeColWidth, rect.y, timeColWidth, rect.height),
                    FormatBeijingTime(img.update_time), EditorStyles.miniLabel))
                {
                    SelectImage(img);
                }
            }
            EditorGUILayout.EndScrollView();

            if (!string.IsNullOrEmpty(selectedImageId))
            {
                var selectedImg = projectImages.Find(x => x.id == selectedImageId);
                var sliceInfo = selectedImg?.sliceCount >= 0 ? $", 切图: {selectedImg.sliceCount}" : "";
                EditorGUILayout.HelpBox($"已选中: {selectedImageName}{sliceInfo}", MessageType.Info);
            }

            SirenixEditorGUI.EndBox();
            EditorGUILayout.EndVertical();
        }

        /// <summary>
        /// 界面列表 + 界面预览 并排显示,中间分隔条可左右拖动,整体高度随窗口自适应。
        /// </summary>
        void DrawListAndPreviewSplit()
        {
            if (projectImages.Count <= 0) return;

            const float splitterWidth = 6f;
            const float minPanelWidth = 180f;
            const float bottomReserve = 220f; // 底部(模块设置+按钮)预留高度

            // 测量当前绘制位置(列表区顶部),用于计算剩余高度
            var markerRect = GUILayoutUtility.GetRect(0, 0);
            if (Event.current.type == EventType.Repaint)
                cachedListTopY = markerRect.y;

            var availHeight = Mathf.Max(200f, position.height - cachedListTopY - bottomReserve);

            // 用一行水平布局承载
            EditorGUILayout.BeginHorizontal(GUILayout.Height(availHeight));

            var totalWidth = EditorGUIUtility.currentViewWidth - 26f; // 扣除box/滚动条边距
            var leftWidth = Mathf.Clamp(totalWidth * splitRatio, minPanelWidth, totalWidth - minPanelWidth - splitterWidth);
            var rightWidth = totalWidth - leftWidth - splitterWidth;

            DrawImageListPanel(leftWidth, availHeight);
            DrawSplitter(splitterWidth, availHeight, totalWidth, minPanelWidth);
            DrawPreviewImage(rightWidth, availHeight);

            EditorGUILayout.EndHorizontal();
        }

        /// <summary>
        /// 绘制并处理可拖动的垂直分隔条,拖动时调整 splitRatio。
        /// </summary>
        void DrawSplitter(float width, float height, float totalWidth, float minPanelWidth)
        {
            var rect = GUILayoutUtility.GetRect(width, width, height, height,
                GUILayout.Width(width), GUILayout.Height(height));

            EditorGUI.DrawRect(rect, new Color(0.15f, 0.15f, 0.15f, 1f));
            var lineRect = new Rect(rect.x + width * 0.5f - 1f, rect.y + 4f, 2f, rect.height - 8f);
            EditorGUI.DrawRect(lineRect, new Color(0.5f, 0.5f, 0.5f, 1f));

            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeHorizontal);

            var e = Event.current;
            switch (e.type)
            {
                case EventType.MouseDown when rect.Contains(e.mousePosition):
                    isDraggingSplitter = true;
                    e.Use();
                    break;
                case EventType.MouseDrag when isDraggingSplitter:
                    // 用分隔条自身的x作为参照,增量调整,避免坐标系偏移
                    var delta = e.delta.x / totalWidth;
                    var minRatio = minPanelWidth / totalWidth;
                    splitRatio = Mathf.Clamp(splitRatio + delta, minRatio, 1f - minRatio);
                    Repaint();
                    e.Use();
                    break;
                case EventType.MouseUp when isDraggingSplitter:
                    isDraggingSplitter = false;
                    EditorPrefs.SetFloat(SplitRatioPrefsKey, splitRatio);
                    e.Use();
                    break;
            }
        }

        void SelectImage(LanhuImageItem img)
        {
            var changed = selectedImageId != img.id;
            selectedImageId = img.id;
            selectedImageName = img.name;
            // 持久化给 AI 管线使用
            EditorPrefs.SetString("LanhuImporter_SelectedImageId", img.id);
            EditorPrefs.SetString("LanhuImporter_SelectedImageName", img.name);
            if (changed || !previewCache.ContainsKey(img.id))
                StartPreviewDownload(img);
            
            // 统计切图数量(如果还未统计)
            if (img.sliceCount < 0)
                StartCountSlices(img);
        }

        void StartCountSlices(LanhuImageItem img)
        {
            StartCoroutine(CountSlicesCoroutine(img));
        }

        System.Collections.IEnumerator CountSlicesCoroutine(LanhuImageItem img)
        {
            var detailUrl = $"https://lanhuapp.com/api/project/image?dds_status=1&image_id={img.id}&team_id={teamId}&project_id={projectId}";
            
            using var www = UnityWebRequest.Get(detailUrl);
            if (!string.IsNullOrEmpty(lanhuCookie))
                www.SetRequestHeader("Cookie", lanhuCookie);
            
            www.SendWebRequest();
            while (!www.isDone)
                yield return null;

            if (www.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[蓝湖转换] 获取切图数量失败: {www.error}");
                yield break;
            }

            var detailResp = JsonUtility.FromJson<LanhuApiImageResponse>(www.downloadHandler.text);
            var jsonDataUrl = detailResp?.result?.versions?[0]?.json_url;
            if (string.IsNullOrEmpty(jsonDataUrl))
            {
                Debug.LogWarning($"[蓝湖转换] 未获取到 json_url for {img.name}");
                yield break;
            }

            using var jsonWww = UnityWebRequest.Get(jsonDataUrl);
            if (!string.IsNullOrEmpty(lanhuCookie))
                jsonWww.SetRequestHeader("Cookie", lanhuCookie);
            
            jsonWww.SendWebRequest();
            while (!jsonWww.isDone)
                yield return null;

            if (jsonWww.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[蓝湖转换] JSON下载失败 for {img.name}: {jsonWww.error}");
                yield break;
            }

            var jsonContent = jsonWww.downloadHandler.text;
            var imageUrls = new List<(string, string)>();
            
            var v1Data = JsonUtility.FromJson<DataV1.LanhuBoardData>(jsonContent);
            var v2Data = JsonUtility.FromJson<DataV2.LanhuSketchData>(jsonContent);

            if (v1Data?.board?.layers != null && v1Data.board.layers.Count > 0)
            {
                Debug.Log($"[蓝湖转换] {img.name} (V1) 开始统计, 顶层图层数: {v1Data.board.layers.Count}");
                CollectImageUrlsV1(v1Data.board.layers, imageUrls);
                Debug.Log($"[蓝湖转换] {img.name} (V1) 统计切图: {imageUrls.Count}");
            }
            else if (v2Data?.info != null && v2Data.info.Count > 0)
            {
                Debug.Log($"[蓝湖转换] {img.name} (V2) 开始统计, 顶层图层数: {v2Data.info.Count}");
                CollectImageUrlsV2(v2Data.info, imageUrls);
                Debug.Log($"[蓝湖转换] {img.name} (V2) 统计切图: {imageUrls.Count}");
            }
            else
            {
                Debug.LogWarning($"[蓝湖转换] 无法解析JSON for {img.name}");
            }

            img.sliceCount = imageUrls.Count;
            Repaint();
        }

        void StartPreviewDownload(LanhuImageItem img)
        {
            if (previewCache.ContainsKey(img.id)) return;

            var previewUrl = img.url;
            if (string.IsNullOrEmpty(previewUrl))
            {
                // url 为空时，通过蓝湖 API 构造预览图地址
                if (string.IsNullOrEmpty(teamId) || string.IsNullOrEmpty(projectId)) return;
                previewUrl = $"https://lanhuapp.com/api/project/image_preview?image_id={img.id}&team_id={teamId}&project_id={projectId}";
            }

            // 取消正在进行的下载
            if (previewRequest != null)
            {
                EditorApplication.update -= PollPreviewDownload;
                previewRequest.Dispose();
                previewRequest = null;
            }

            previewLoading = true;
            previewRequestImageId = img.id;
            previewRequest = UnityWebRequest.Get(previewUrl);
            if (!string.IsNullOrEmpty(lanhuCookie))
                previewRequest.SetRequestHeader("Cookie", lanhuCookie);
            
            // 抑制Unity关于Referer的警告,但保留Referer头(下载预览图必需)
            #pragma warning disable CS0618
            previewRequest.SetRequestHeader("Referer", "https://lanhuapp.com/");
            #pragma warning restore CS0618
            previewRequest.SendWebRequest();
            EditorApplication.update += PollPreviewDownload;
        }

        void PollPreviewDownload()
        {
            if (previewRequest == null || !previewRequest.isDone) return;

            EditorApplication.update -= PollPreviewDownload;

            if (previewRequest.result == UnityWebRequest.Result.Success)
            {
                var data = previewRequest.downloadHandler.data;
                if (data != null && data.Length > 0)
                {
                    var tex = new Texture2D(2, 2);
                    if (tex.LoadImage(data))
                        previewCache[previewRequestImageId] = tex;
                    else
                    {
                        DestroyImmediate(tex);
                        Debug.LogWarning($"[蓝湖转换] 预览图解码失败, url: {previewRequest.url}");
                    }
                }
            }
            else
            {
                Debug.LogWarning($"[蓝湖转换] 预览图下载失败: {previewRequest.error}, url: {previewRequest.url}");
            }

            previewRequest.Dispose();
            previewRequest = null;
            previewLoading = false;
            Repaint();
        }

        void DrawPreviewImage(float panelWidth, float panelHeight)
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(panelWidth), GUILayout.Height(panelHeight));
            SirenixEditorGUI.BeginBox();
            GUILayout.Label("界面预览", EditorStyles.boldLabel);

            // 预览贴图区域填满剩余空间,按比例缩放
            var imgRect = GUILayoutUtility.GetRect(panelWidth, panelHeight,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            if (string.IsNullOrEmpty(selectedImageId))
            {
                GUI.Box(imgRect, "未选中界面");
            }
            else if (previewLoading)
            {
                GUI.Box(imgRect, "预览图加载中...");
            }
            else if (previewCache.TryGetValue(selectedImageId, out var tex) && tex != null)
            {
                EditorGUI.DrawPreviewTexture(imgRect, tex, null, ScaleMode.ScaleToFit);
            }
            else
            {
                GUI.Box(imgRect, "无预览图");
            }

            SirenixEditorGUI.EndBox();
            EditorGUILayout.EndVertical();
        }

        void DrawSortColumnHeader(string label, int column, float width = 0)
        {
            var arrow = sortColumn == column ? (sortAscending ? " ▲" : " ▼") : "";
            var style = new GUIStyle(EditorStyles.toolbarButton)
            {
                alignment = TextAnchor.MiddleLeft,
                fontStyle = sortColumn == column ? FontStyle.Bold : FontStyle.Normal
            };

            var clicked = width > 0
                ? GUILayout.Button(label + arrow, style, GUILayout.Width(width))
                : GUILayout.Button(label + arrow, style);

            if (clicked)
            {
                if (sortColumn == column)
                    sortAscending = !sortAscending;
                else
                {
                    sortColumn = column;
                    sortAscending = true;
                }
                SortProjectImages();
            }
        }

        void DrawScaleSection()
        {
            SirenixEditorGUI.BeginBox();
            DrawSectionHeader("比例设置", ColorScale);
            EditorGUILayout.Space(4);

            useTargetWidth = EditorGUILayout.Toggle("按指定宽度缩放", useTargetWidth);
            if (useTargetWidth)
                targetWidth = EditorGUILayout.FloatField("目标 UI 宽度", targetWidth);
            else
                scaleFactor = EditorGUILayout.FloatField("手动缩放倍数", scaleFactor);

            SirenixEditorGUI.EndBox();
        }

        void DrawModuleSection()
        {
            SirenixEditorGUI.BeginBox();
            DrawSectionHeader("模块设置", ColorModule);
            EditorGUILayout.Space(4);

            EditorGUILayout.BeginHorizontal();
            currentModulePath = EditorGUILayout.TextField("当前界面模块", currentModulePath);
            if (GUILayout.Button("选择", GUILayout.Width(50)))
            {
                var path = EditorUtility.OpenFolderPanel("选择当前界面模块目录", "Assets", "");
                if (!string.IsNullOrEmpty(path) && path.StartsWith(Application.dataPath))
                    currentModulePath = "Assets" + path.Substring(Application.dataPath.Length);
            }
            EditorGUILayout.EndHorizontal();

            var newSuffix = EditorGUILayout.TextField("精灵导入目录后缀", spriteOutputSuffix);
            if (newSuffix != spriteOutputSuffix)
            {
                spriteOutputSuffix = newSuffix;
                EditorPrefs.SetString(SpriteOutputPrefsKey, spriteOutputSuffix);
            }

            if (!string.IsNullOrEmpty(currentModulePath) && !string.IsNullOrEmpty(spriteOutputSuffix))
                EditorGUILayout.HelpBox($"精灵导入目录: {currentModulePath}/{spriteOutputSuffix}", MessageType.None);

            SirenixEditorGUI.EndBox();
        }

        void DrawPublicModulesSection()
        {
            SirenixEditorGUI.BeginBox();
            DrawSectionHeader("公共模块目录", ColorModule);
            EditorGUILayout.Space(4);

            publicModuleTree.Draw(false);

            if (GUILayout.Button("+ 添加公共模块目录"))
            {
                var path = EditorUtility.OpenFolderPanel("选择公共模块目录", "Assets", "");
                if (!string.IsNullOrEmpty(path) && path.StartsWith(Application.dataPath))
                {
                    publicModulePaths.Add("Assets" + path.Substring(Application.dataPath.Length));
                    SavePublicModules();
                }
            }

            SirenixEditorGUI.EndBox();
        }

        void DrawFontSection()
        {
            SirenixEditorGUI.BeginBox();
            DrawSectionHeader("字体目录", ColorFont);
            EditorGUILayout.Space(4);

            fontDirTree.Draw(false);

            if (GUILayout.Button("+ 添加字体目录"))
            {
                var path = EditorUtility.OpenFolderPanel("选择字体目录", "Assets", "");
                if (!string.IsNullOrEmpty(path) && path.StartsWith(Application.dataPath))
                {
                    fontDirPaths.Add("Assets" + path.Substring(Application.dataPath.Length));
                    SaveFontDirs();
                }
            }

            SirenixEditorGUI.EndBox();
        }

        void DrawExternalUISection()
        {
            SirenixEditorGUI.BeginBox();
            DrawSectionHeader("外部UI目录", ColorExternalUI);
            EditorGUILayout.Space(4);

            externalUITree.Draw(false);

            if (GUILayout.Button("+ 添加外部UI目录"))
            {
                var path = EditorUtility.OpenFolderPanel("选择外部UI目录", "", "");
                if (!string.IsNullOrEmpty(path))
                {
                    if (path.StartsWith(Application.dataPath))
                        path = "Assets" + path.Substring(Application.dataPath.Length);
                    externalUIDirPaths.Add(path);
                    SaveExternalUIDirs();
                }
            }

            SirenixEditorGUI.EndBox();

            EditorGUILayout.Space(6);

            SirenixEditorGUI.BeginBox();
            DrawSectionHeader("其他设置", ColorExternalUI);
            EditorGUILayout.Space(4);

            EditorGUILayout.BeginHorizontal();
            var newCacheDir = EditorGUILayout.TextField("预览图缓存目录", imageCacheDirPath);
            if (newCacheDir != imageCacheDirPath)
            {
                imageCacheDirPath = newCacheDir;
                EditorPrefs.SetString(ImageCacheDirPrefsKey, imageCacheDirPath);
            }
            if (GUILayout.Button("选择", GUILayout.Width(50)))
            {
                var path = EditorUtility.OpenFolderPanel("选择预览图缓存目录", "Assets", "");
                if (!string.IsNullOrEmpty(path) && path.StartsWith(Application.dataPath))
                {
                    imageCacheDirPath = "Assets" + path.Substring(Application.dataPath.Length);
                    EditorPrefs.SetString(ImageCacheDirPrefsKey, imageCacheDirPath);
                }
            }
            EditorGUILayout.EndHorizontal();

            // 命名->组件绑定配置
            EditorGUILayout.BeginHorizontal();
            var newConfig = (LanhuComponentBindingConfig)EditorGUILayout.ObjectField(
                "组件绑定配置", componentBindingConfig, typeof(LanhuComponentBindingConfig), false);
            if (newConfig != componentBindingConfig)
                SetBindingConfig(newConfig);
            if (componentBindingConfig != null && GUILayout.Button("编辑", GUILayout.Width(50)))
                Selection.activeObject = componentBindingConfig;
            if (GUILayout.Button("新建", GUILayout.Width(50)))
                CreateBindingConfig();
            EditorGUILayout.EndHorizontal();

            SirenixEditorGUI.EndBox();
        }

        void SetBindingConfig(LanhuComponentBindingConfig config)
        {
            componentBindingConfig = config;
            var guid = config != null
                ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(config))
                : "";
            EditorPrefs.SetString(BindingConfigPrefsKey, guid);
        }

        void CreateBindingConfig()
        {
            var path = EditorUtility.SaveFilePanelInProject(
                "新建组件绑定配置", "LanhuComponentBindingConfig", "asset",
                "选择配置保存位置", "Assets");
            if (string.IsNullOrEmpty(path)) return;

            var config = ScriptableObject.CreateInstance<LanhuComponentBindingConfig>();
            AssetDatabase.CreateAsset(config, path);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            SetBindingConfig(config);
            Selection.activeObject = config;
        }

        void DrawActionButton()
        {
            var oldBg = GUI.backgroundColor;
            
            // 下载全部切图按钮
            GUI.backgroundColor = new Color(0.3f, 0.7f, 0.9f);
            if (GUILayout.Button("下载全部切图", GUILayout.Height(28)))
                StartDownloadAllSlices();
            
            // 转换并生成界面按钮
            GUI.backgroundColor = new Color(0.4f, 0.85f, 0.4f);
            if (GUILayout.Button("开始转换并生成界面", GUILayout.Height(30)))
                StartProcess();

            // 复制信息交给 Agent 生成代码
            GUI.backgroundColor = new Color(0.6f, 0.4f, 0.9f);
            if (GUILayout.Button("复制信息交给Agent生成代码", GUILayout.Height(26)))
                CopyContextForAgent();
            
            GUI.backgroundColor = oldBg;
        }

        #endregion

        #region Processing

        /// <summary>
        /// 将当前蓝湖设计上下文复制到剪贴板，供用户粘贴给 AI Agent。
        /// AI 可利用 UnityMCP 完成: 拉取JSON→解析→创建UI→后处理→Prefab。
        /// </summary>
        void CopyContextForAgent()
        {
            // 持久化关键状态，确保 AI 管线能读取
            if (!string.IsNullOrEmpty(selectedImageId))
            {
                EditorPrefs.SetString("LanhuImporter_SelectedImageId", selectedImageId);
                EditorPrefs.SetString("LanhuImporter_SelectedImageName", selectedImageName);
            }

            var sb = new System.Text.StringBuilder();

            sb.AppendLine("=== 蓝湖 UI 设计上下文 ===");
            sb.AppendLine();

            // 1. 数据源
            sb.AppendLine("[数据源]");
            sb.AppendLine($"导入模式: {importMode}");
            if (importMode == ImportMode.JsonUrl)
            {
                sb.AppendLine($"蓝湖URL: {jsonUrl}");
                sb.AppendLine("蓝湖凭据: 已配置（不会导出）");
                if (!string.IsNullOrEmpty(selectedImageId))
                    sb.AppendLine($"选中界面: {selectedImageName} (id={selectedImageId})");
            }
            else
            {
                sb.AppendLine($"JSON文件: {jsonFilePath}");
            }
            sb.AppendLine();

            // 2. 比例设置
            sb.AppendLine("[比例设置]");
            sb.AppendLine($"缩放倍数: {scaleFactor}");
            sb.AppendLine($"按指定宽度: {(useTargetWidth ? $"{targetWidth}" : "不使用")}");
            sb.AppendLine();

            // 3. 模块路径
            sb.AppendLine("[模块路径]");
            sb.AppendLine($"当前模块: {currentModulePath}");
            sb.AppendLine($"精灵后缀: {spriteOutputSuffix}");
            sb.AppendLine();

            // 4. 公共模块
            sb.AppendLine("[公共模块目录]");
            foreach (var p in publicModulePaths)
                sb.AppendLine($"  - {p}");
            sb.AppendLine();

            // 5. 字体目录
            sb.AppendLine("[字体目录]");
            foreach (var p in fontDirPaths)
                sb.AppendLine($"  - {p}");
            sb.AppendLine();

            // 6. 组件绑定配置
            sb.AppendLine("[组件绑定]");
            if (componentBindingConfig != null)
            {
                var configGuid = EditorPrefs.GetString("LanhuImporter_BindingConfig", "");
                sb.AppendLine($"配置GUID: {configGuid}");
                sb.AppendLine($"绑定规则数: {componentBindingConfig.bindings.Count}");
                foreach (var b in componentBindingConfig.bindings)
                    sb.AppendLine($"  {b.keyword}({b.matchMode}) → {b.components.Count} 脚本");
            }
            else
            {
                sb.AppendLine("未配置");
            }
            sb.AppendLine();

            // 7. ViewName 推导
            var suggestViewName = DeriveViewName(selectedImageName);
            sb.AppendLine("[ViewName]");
            if (!string.IsNullOrEmpty(suggestViewName))
                sb.AppendLine(suggestViewName);
            else
                sb.AppendLine("(需 AI 根据功能命名，如 SupplyShopView、RechargeView)");
            sb.AppendLine();

            // 8. 持久化
            if (!string.IsNullOrEmpty(suggestViewName))
                EditorPrefs.SetString("LanhuImporter_ViewName", suggestViewName);
            else
                EditorPrefs.DeleteKey("LanhuImporter_ViewName");
            EditorPrefs.SetString("LanhuImporter_Category", "Main");

            GUIUtility.systemCopyBuffer = sb.ToString();
            Debug.Log("[蓝湖] 设计上下文已复制到剪贴板，可粘贴给 AI Agent");
            // 同时输出到控制台方便查看
            Debug.Log(sb.ToString());
        }

        void StartProcess()
        {
            try
            {
                var jsonContent = string.Empty;

                if (importMode == ImportMode.JsonUrl)
                {
                    var isDirectJson = jsonUrl.Contains("SketchJSONURL");
                    if (isDirectJson)
                    {
                        jsonContent = HttpGet(jsonUrl);
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(selectedImageId))
                        {
                            Debug.LogError("[蓝湖转换] 请先获取项目列表并选择一个界面");
                            return;
                        }
                        jsonContent = FetchImageJsonContent(selectedImageId);
                    }
                    if (string.IsNullOrEmpty(jsonContent)) return;
                }
                else
                {
                    if (string.IsNullOrEmpty(jsonFilePath)) return;
                    jsonContent = System.IO.File.ReadAllText(jsonFilePath);
                }

                var v1Data = JsonUtility.FromJson<DataV1.LanhuBoardData>(jsonContent);
                var v2Data = JsonUtility.FromJson<DataV2.LanhuSketchData>(jsonContent);
                if (v1Data?.board?.layers != null && v1Data.board.layers.Count > 0)
                {
                    ProcessV1(v1Data);
                }
                else if (v2Data?.info != null && v2Data.info.Count > 0)
                {
                    ProcessV2(v2Data);
                }
                else
                {
                    Debug.LogError($"[蓝湖转换] 无法解析");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[蓝湖转换] 出错: {e.Message}");
            }
        }

        void ProcessV2(DataV2.LanhuSketchData sketchData)
        {
            var finalScale = scaleFactor;
            if (useTargetWidth && targetWidth > 0)
                finalScale = targetWidth / sketchData.info[0].width;

            DataV2.LanhuLayerInfo rootData = null;
            var map = new Dictionary<string, DataV2.LanhuLayerInfo>();
            foreach (var item in sketchData.info)
                map[item.id] = item;

            foreach (var item in sketchData.info)
            {
                if (string.IsNullOrEmpty(item.parentID) || !map.ContainsKey(item.parentID))
                {
                    rootData = item;
                    rootData.isRoot = true;
                }
                else
                {
                    map[item.parentID].children.Add(item);
                }
            }

            var canvases = FindObjectsOfType<Canvas>();
            var canvas = canvases.Length > 0 ? canvases[^1] : null;
            if (canvas == null) canvas = new GameObject("Canvas").AddComponent<Canvas>();
            var rootNode = CreateLayerNodeV2(rootData, canvas.transform, finalScale, rootData.width, rootData.height);
            WrapChildrenInGenerate(rootNode.transform);
            CreatePreviewNode(rootNode.transform);
            OptimizeTransform((RectTransform)rootNode.transform);

            Debug.Log($"UI生成完毕. name:{rootData.name}", rootNode);
        }

        void ProcessV1(DataV1.LanhuBoardData data)
        {
            var board = data.board;
            var artRect = board.artboard.artboardRect;
            var rootWidth = artRect.right - artRect.left;
            var rootHeight = artRect.bottom - artRect.top;

            var finalScale = scaleFactor;
            if (useTargetWidth && targetWidth > 0)
                finalScale = targetWidth / rootWidth;

            var canvases = FindObjectsOfType<Canvas>();
            var canvas = canvases.Length > 0 ? canvases[^1] : null;
            if (canvas == null) canvas = new GameObject("Canvas").AddComponent<Canvas>();

            var rootNode = new GameObject(board.name);
            var rootRt = rootNode.AddComponent<RectTransform>();
            rootRt.pivot = rootRt.anchorMax = rootRt.anchorMin = new Vector2(0.5f, 0.5f);
            rootRt.sizeDelta = new Vector2(rootWidth * finalScale, rootHeight * finalScale);
            rootRt.anchoredPosition = Vector2.zero;
            rootNode.transform.SetParent(canvas.transform);

            if (board.layers != null)
            {
                // 反转遍历：蓝湖数据中 layers 从顶层到底层排列，
                // 但 Unity sibling index 越大越靠前渲染，需要从底层到顶层创建
                for (int i = board.layers.Count - 1; i >= 0; i--)
                    CreateLayerNodeV1(board.layers[i], rootNode.transform, finalScale, rootWidth, rootHeight);
            }

            WrapChildrenInGenerate(rootNode.transform);
            CreatePreviewNode(rootNode.transform);
            OptimizeTransform(rootRt);
            Debug.Log($"[蓝湖转换] V1 UI生成完毕. name:{board.name}", rootNode);
        }

        #endregion

        #region Node Creation (V2)

        GameObject CreateLayerNodeV2(DataV2.LanhuLayerInfo info, Transform parent, float scale, float rootWidth, float rootHeight)
        {
            var node = new GameObject(info.name);
            var rt = node.AddComponent<RectTransform>();

            SetBaseTransform(rt, info, scale, rootWidth, rootHeight);

            if (parent != null) node.transform.SetParent(parent);

            rt.localEulerAngles = new Vector3(info.isFlippedVertical ? 180 : 0, info.isFlippedHorizontal ? 180 : 0, 0);

            // ─── 基础组件识别流水线 ───
            if (info.type == "text")
            {
                SetTextLayerV2(node, info, scale);
            }
            else if (IsImageComponent(info.name))
            {
                SetImageLayerV2(node, info, scale);
            }

            // 递归创建子节点（反转遍历，保持前后层级正确）
            if (info.children != null)
            {
                for (int i = info.children.Count - 1; i >= 0; i--)
                    CreateLayerNodeV2(info.children[i], node.transform, scale, rootWidth, rootHeight);
            }

            // ─── 特殊组件识别 ───
            ApplyComponentBindings(node, info.name);
            TryAddGradientColor(node, info.fills);
            TryAddScrollRect(node);
            // [在此添加更多组件识别]

            // 剔除无效节点：没有 Image、没有 Text、也没有子节点
            if (!info.isRoot && !node.GetComponent<Image>() && !node.GetComponent<TextMeshProUGUI>() && node.transform.childCount == 0)
            {
                DestroyImmediate(node);
                return null;
            }

            return node;
        }

        void SetBaseTransform(RectTransform rt, DataV2.LanhuLayerInfo info, float scale, float rootWidth, float rootHeight)
        {
            rt.pivot = rt.anchorMax = rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(info.width * scale, info.height * scale);

            if (info.isRoot)
            {
                rt.anchoredPosition = Vector2.zero;
            }
            else
            {
                var posX = (info.left * scale) + (info.width * scale / 2f) - (rootWidth * scale / 2f);
                var posY = (rootHeight * scale / 2f) - (info.top * scale) - (info.height * scale / 2f);
                rt.anchoredPosition = new Vector2(posX, posY);
            }
        }

        void SetTextLayerV2(GameObject go, DataV2.LanhuLayerInfo info, float scale)
        {
            var textComp = go.AddComponent<TextMeshProUGUI>();
            if (info.font == null) return;

            textComp.raycastTarget = false;
            textComp.richText = true;
            textComp.fontSize = info.font.size * scale;

            string fontName = null;
            if (info.font.styles != null && info.font.styles.Count > 0)
            {
                var firstStyle = info.font.styles[0];
                fontName = firstStyle.font;

                textComp.alignment = firstStyle.alignment switch
                {
                    0 => TextAlignmentOptions.MidlineLeft,
                    1 => TextAlignmentOptions.Midline,
                    2 => TextAlignmentOptions.MidlineRight,
                    _ => TextAlignmentOptions.Midline,
                };
            }

            if (string.IsNullOrEmpty(fontName))
                fontName = info.font.displayName;

            var foundFont = SearchFont(fontName);
            if (foundFont != null)
                textComp.font = foundFont;

            if (info.font.styles != null && info.font.styles.Count > 0)
            {
                if (info.font.styles.Count > 1)
                {
                    var richText = "";
                    foreach (var s in info.font.styles)
                    {
                        var hex = ColorUtility.ToHtmlStringRGBA(s.color);
                        var fontStyle = GetFontStyle(s.font);
                        if (fontStyle == FontStyle.Normal)
                            richText += $"<color=#{hex}>{s.content}</color>";
                        else
                            richText += $"<color=#{hex}><b>{s.content}</b></color>";
                    }
                    textComp.text = richText;
                }
                else
                {
                    textComp.text = info.font.content;
                    textComp.color = info.font.styles[0].color;
                    textComp.fontStyle = GetFontStyle(fontName) == FontStyle.Bold ? FontStyles.Bold : FontStyles.Normal;
                }
            }
            else
            {
                textComp.text = info.font.content;
            }

            textComp.enableWordWrapping = true;
            textComp.overflowMode = TextOverflowModes.Truncate;

            textComp.ForceMeshUpdate();
            var preferredW = textComp.preferredWidth;
            var preferredH = textComp.preferredHeight;
            var finalWidth = Mathf.Max(info.width * scale, preferredW) + 1f;
            var finalHeight = Mathf.Max(info.height * scale, preferredH) + 1f;

            textComp.rectTransform.sizeDelta = new Vector2(finalWidth, finalHeight);
        }

        void SetImageLayerV2(GameObject go, DataV2.LanhuLayerInfo info, float scale)
        {
            var img = go.AddComponent<Image>();
            img.raycastTarget = true;

            var sprite = SearchSprite(info.name);
            if (sprite != null)
            {
                img.sprite = sprite;
                img.color = Color.white;

                if (sprite.border != Vector4.zero)
                    img.type = Image.Type.Sliced;

                if (info.fills != null && info.fills.Count > 0)
                {
                    var colorStyle = info.fills[0].color;
                    if (colorStyle != null)
                        img.color = colorStyle;
                }
                return;
            }
        }

        #endregion

        #region Node Creation (V1)

        GameObject CreateLayerNodeV1(DataV1.LanhuLayer layer, Transform parent, float scale, float rootWidth, float rootHeight)
        {
            var node = new GameObject(layer.name);
            var rt = node.AddComponent<RectTransform>();

            rt.pivot = rt.anchorMax = rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(layer.width * scale, layer.height * scale);

            var posX = (layer.left * scale) + (layer.width * scale / 2f) - (rootWidth * scale / 2f);
            var posY = (rootHeight * scale / 2f) - (layer.top * scale) - (layer.height * scale / 2f);
            rt.anchoredPosition = new Vector2(posX, posY);

            if (parent != null) node.transform.SetParent(parent);

            // ─── 基础组件识别流水线 ───
            if (layer.type == "textLayer")
            {
                SetTextLayerV1(node, layer, scale);
            }
            else if (IsImageComponent(layer.name))
            {
                SetImageLayerV1(node, layer, scale);
            }

            // 递归创建子节点（反转遍历，保持前后层级正确）
            if (layer.layers != null)
            {
                for (int i = layer.layers.Count - 1; i >= 0; i--)
                    CreateLayerNodeV1(layer.layers[i], node.transform, scale, rootWidth, rootHeight);
            }

            // ─── 特殊组件识别 ───
            ApplyComponentBindings(node, layer.name);
            TryAddGradientColor(node, layer.fills);
            TryAddScrollRect(node);
            // [在此添加更多组件识别]

            // 剔除无效节点：没有 Image、没有 Text、也没有子节点
            if (!node.GetComponent<Image>() && !node.GetComponent<TextMeshProUGUI>() && node.transform.childCount == 0)
            {
                DestroyImmediate(node);
                return null;
            }

            return node;
        }

        void SetTextLayerV1(GameObject go, DataV1.LanhuLayer layer, float scale)
        {
            var textComp = go.AddComponent<TextMeshProUGUI>();
            var textInfo = layer.textInfo;
            if (textInfo == null) return;

            textComp.raycastTarget = false;
            textComp.richText = true;
            textComp.fontSize = textInfo.size * scale;

            var fontName = textInfo.fontName;
            var foundFont = SearchFont(fontName);
            if (foundFont != null)
                textComp.font = foundFont;

            textComp.alignment = textInfo.justification switch
            {
                "left" => TextAlignmentOptions.MidlineLeft,
                "center" => TextAlignmentOptions.Midline,
                "right" => TextAlignmentOptions.MidlineRight,
                _ => TextAlignmentOptions.Midline,
            };

            if (textInfo.textStyleRange != null && textInfo.textStyleRange.Count > 1)
            {
                var richText = "";
                foreach (var range in textInfo.textStyleRange)
                {
                    var style = range.textStyle;
                    if (style == null) continue;

                    var from = range.from;
                    var to = range.to;
                    if (from >= textInfo.text.Length) continue;
                    if (to > textInfo.text.Length) to = textInfo.text.Length;

                    var segment = textInfo.text.Substring(from, to - from);
                    var c = style.color != null ? (Color)style.color : (textInfo.color != null ? (Color)textInfo.color : Color.white);
                    var hex = ColorUtility.ToHtmlStringRGBA(c);

                    var fontStyle = GetFontStyle(style.fontStyleName ?? style.fontName);
                    if (fontStyle == FontStyle.Bold)
                        richText += $"<color=#{hex}><b>{segment}</b></color>";
                    else
                        richText += $"<color=#{hex}>{segment}</color>";
                }
                textComp.text = richText;
            }
            else
            {
                textComp.text = textInfo.text;
                if (textInfo.color != null)
                    textComp.color = textInfo.color;
                textComp.fontStyle = GetFontStyle(textInfo.fontStyleName ?? fontName) == FontStyle.Bold ? FontStyles.Bold : FontStyles.Normal;
            }

            textComp.enableWordWrapping = true;
            textComp.overflowMode = TextOverflowModes.Truncate;

            textComp.ForceMeshUpdate();
            var preferredW = textComp.preferredWidth;
            var preferredH = textComp.preferredHeight;
            var finalWidth = Mathf.Max(layer.width * scale, preferredW) + 1f;
            var finalHeight = Mathf.Max(layer.height * scale, preferredH) + 1f;
            textComp.rectTransform.sizeDelta = new Vector2(finalWidth, finalHeight);
        }

        void SetImageLayerV1(GameObject go, DataV1.LanhuLayer layer, float scale)
        {
            var img = go.AddComponent<Image>();
            img.raycastTarget = true;

            var sprite = SearchSprite(layer.name);
            if (sprite != null)
            {
                img.sprite = sprite;
                img.color = Color.white;

                if (sprite.border != Vector4.zero)
                    img.type = Image.Type.Sliced;

                return;
            }
        }

        #endregion

        #region Asset Search

        Sprite SearchSprite(string spriteName)
        {
            if (!string.IsNullOrEmpty(currentModulePath))
            {
                var sprite = SearchLooseSprite(spriteName, currentModulePath);
                if (sprite != null) return sprite;
            }

            foreach (var modulePath in publicModulePaths)
            {
                var sprite = SearchLooseSprite(spriteName, modulePath);
                if (sprite != null) return sprite;
            }

            foreach (var externalDir in externalUIDirPaths)
            {
                if (string.IsNullOrEmpty(externalDir)) continue;
                var isProjectInternal = externalDir.StartsWith("Assets");
                if (isProjectInternal)
                {
                    var sprite = SearchLooseSprite(spriteName, externalDir);
                    if (sprite != null)
                    {
                        var copied = CopySpriteToOutput(sprite);
                        if (copied != null) return copied;
                        return sprite;
                    }
                }
                else
                {
                    var copied = SearchExternalAndCopy(spriteName, externalDir);
                    if (copied != null) return copied;
                }
            }

            return null;
        }

        Sprite SearchLooseSprite(string spriteName, string folderPath)
        {
            var guids = AssetDatabase.FindAssets($"{spriteName} t:Sprite", new[] { folderPath });
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var assets = AssetDatabase.LoadAllAssetsAtPath(path);
                foreach (var asset in assets)
                {
                    if (asset is Sprite s && s.name == spriteName)
                        return s;
                }
            }
            return null;
        }

        TMP_FontAsset SearchFont(string fontName)
        {
            if (fontDirPaths.Count == 0) return null;
            if (string.IsNullOrEmpty(fontName)) return null;

            foreach (var dirPath in fontDirPaths)
            {
                var guids = AssetDatabase.FindAssets("t:TMP_FontAsset", new[] { dirPath });
                foreach (var guid in guids)
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
                    if (font != null && string.Equals(font.name, fontName, StringComparison.OrdinalIgnoreCase))
                        return font;
                }
            }

            foreach (var dirPath in fontDirPaths)
            {
                var guids = AssetDatabase.FindAssets("t:TMP_FontAsset", new[] { dirPath });
                foreach (var guid in guids)
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
                    if (font != null && font.name.IndexOf(fontName, StringComparison.OrdinalIgnoreCase) >= 0)
                        return font;
                }
            }

            var guids2 = AssetDatabase.FindAssets("t:TMP_FontAsset", fontDirPaths.ToArray());
            foreach (var guid in guids2)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
                if (font != null) return font;
            }

            return null;
        }

        string GetSpriteOutputPath()
        {
            if (string.IsNullOrEmpty(currentModulePath) || string.IsNullOrEmpty(spriteOutputSuffix))
                return null;
            return $"{currentModulePath}/{spriteOutputSuffix}";
        }

        Sprite CopySpriteToOutput(Sprite sourceSprite)
        {
            var outputPath = GetSpriteOutputPath();
            if (string.IsNullOrEmpty(outputPath)) return null;

            var srcPath = AssetDatabase.GetAssetPath(sourceSprite);
            if (string.IsNullOrEmpty(srcPath)) return null;

            var fullOutputDir = System.IO.Path.Combine(Application.dataPath, outputPath.Substring("Assets/".Length));
            if (!System.IO.Directory.Exists(fullOutputDir))
                System.IO.Directory.CreateDirectory(fullOutputDir);

            var fileName = System.IO.Path.GetFileName(srcPath);
            var destPath = $"{outputPath}/{fileName}";

            if (AssetDatabase.LoadAssetAtPath<Sprite>(destPath) != null)
            {
                var assets = AssetDatabase.LoadAllAssetsAtPath(destPath);
                foreach (var asset in assets)
                {
                    if (asset is Sprite s && s.name == sourceSprite.name)
                        return s;
                }
            }

            if (!AssetDatabase.CopyAsset(srcPath, destPath))
            {
                Debug.LogWarning($"[蓝湖转换] 拷贝图片失败: {srcPath} -> {destPath}");
                return null;
            }

            AssetDatabase.ImportAsset(destPath);

            var copiedAssets = AssetDatabase.LoadAllAssetsAtPath(destPath);
            foreach (var asset in copiedAssets)
            {
                if (asset is Sprite s && s.name == sourceSprite.name)
                    return s;
            }

            return null;
        }

        Sprite SearchExternalAndCopy(string spriteName, string externalDir)
        {
            var outputPath = GetSpriteOutputPath();
            if (string.IsNullOrEmpty(outputPath)) return null;
            if (!System.IO.Directory.Exists(externalDir)) return null;

            var extensions = new[] { "*.png", "*.jpg", "*.jpeg", "*.tga", "*.psd", "*.bmp" };
            foreach (var ext in extensions)
            {
                var files = System.IO.Directory.GetFiles(externalDir, ext, System.IO.SearchOption.AllDirectories);
                foreach (var filePath in files)
                {
                    var fileNameNoExt = System.IO.Path.GetFileNameWithoutExtension(filePath);
                    if (!string.Equals(fileNameNoExt, spriteName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var fullOutputDir = System.IO.Path.Combine(Application.dataPath, outputPath.Substring("Assets/".Length));
                    if (!System.IO.Directory.Exists(fullOutputDir))
                        System.IO.Directory.CreateDirectory(fullOutputDir);

                    var fileName = System.IO.Path.GetFileName(filePath);
                    var destPath = $"{outputPath}/{fileName}";
                    var fullDestPath = System.IO.Path.Combine(Application.dataPath, destPath.Substring("Assets/".Length));

                    if (System.IO.File.Exists(fullDestPath))
                    {
                        var assets = AssetDatabase.LoadAllAssetsAtPath(destPath);
                        foreach (var asset in assets)
                        {
                            if (asset is Sprite s && s.name == spriteName)
                                return s;
                        }
                    }

                    System.IO.File.Copy(filePath, fullDestPath, true);
                    AssetDatabase.ImportAsset(destPath);

                    var imported = AssetDatabase.LoadAllAssetsAtPath(destPath);
                    foreach (var asset in imported)
                    {
                        if (asset is Sprite s && s.name == spriteName)
                            return s;
                    }

                    foreach (var asset in imported)
                    {
                        if (asset is Sprite s)
                            return s;
                    }
                }
            }

            return null;
        }

        #endregion

        #region Component Recognition
        // 组件识别方法，按流水线调用顺序排列。

        /// <summary>
        /// 配置驱动的组件挂载: 按图层名匹配绑定配置,挂载对应的脚本组件。
        /// 替代原先硬编码的按钮识别,支持一个命名挂载多个脚本。
        /// </summary>
        void ApplyComponentBindings(GameObject go, string layerName)
        {
            if (componentBindingConfig == null) return;

            var types = componentBindingConfig.ResolveComponentTypes(layerName);
            foreach (var type in types)
            {
                // 已有同类型组件则跳过,避免重复挂载
                if (go.GetComponent(type) != null) continue;

                var comp = go.AddComponent(type);

                // Selectable(Button等)自动绑定 targetGraphic
                if (comp is Selectable selectable && go.TryGetComponent<Graphic>(out var graphic))
                    selectable.targetGraphic = graphic;
            }
        }

        /// <summary>
        /// 渐变色识别: fills[0].gradient 有数据时添加 GradientColor 组件。
        /// 注意: GradientColor 是当前项目特有的脚本（位于 Assembly-CSharp），此处通过反射添加。
        /// </summary>
        void TryAddGradientColor(GameObject go, List<DataV2.LanhuFillStyle> fills)
        {
            if (!go.TryGetComponent<Image>(out var img)) return;
            if (fills == null || fills.Count == 0) return;
            var gradient = fills[0].gradient;
            if (gradient == null || gradient.colorStops == null || gradient.colorStops.Count < 2) return;

            var gradientColorType = AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(a => a.GetTypes())
                .FirstOrDefault(t => t.Name == "GradientColor");

            if (gradientColorType == null)
            {
                Debug.LogWarning("[蓝湖转换] 未找到 GradientColor 脚本，跳过渐变设置");
                return;
            }

            var comp = go.AddComponent(gradientColorType);

            var firstColor = gradient.colorStops[0].color;
            var lastColor = gradient.colorStops[gradient.colorStops.Count - 1].color;

            var bottomColor = firstColor != null ? (Color)firstColor : Color.white;
            var topColor = lastColor != null ? (Color)lastColor : Color.white;

            gradientColorType.GetField("bottomColor").SetValue(comp, bottomColor);
            gradientColorType.GetField("topColor").SetValue(comp, topColor);

            if (gradient.from != null && gradient.to != null)
            {
                var dx = Mathf.Abs(gradient.from.x - gradient.to.x);
                var dy = Mathf.Abs(gradient.from.y - gradient.to.y);
                var directionType = gradientColorType.GetNestedType("Direction");
                var directionValue = dx >= dy
                    ? Enum.Parse(directionType, "Horizontal")
                    : Enum.Parse(directionType, "Vertical");
                gradientColorType.GetField("GradientType").SetValue(comp, directionValue);
            }
        }

        /// <summary>
        /// 滚动列表识别: 子节点宽高一致且按固定间距排列时添加 ScrollRect。
        /// </summary>
        void TryAddScrollRect(GameObject go)
        {
            if (!go.TryGetComponent<RectTransform>(out var rt)) return;

            var children = new List<RectTransform>();
            foreach (RectTransform child in rt)
            {
                if (child.name.StartsWith("_")) continue;
                children.Add(child);
            }

            if (children.Count < 2) return;

            // 检查所有子节点尺寸是否一致
            var refSize = children[0].sizeDelta;
            const float tolerance = 2f;
            foreach (var child in children)
            {
                if (Mathf.Abs(child.sizeDelta.x - refSize.x) > tolerance ||
                    Mathf.Abs(child.sizeDelta.y - refSize.y) > tolerance)
                    return;
            }

            // 判断排列方向: 水平 or 垂直
            var sortedByX = children.OrderBy(c => c.anchoredPosition.x).ToList();
            var sortedByY = children.OrderByDescending(c => c.anchoredPosition.y).ToList();
            bool isHorizontal = IsEvenlySpaced(sortedByX, true);
            bool isVertical = IsEvenlySpaced(sortedByY, false);

            if (!isHorizontal && !isVertical) return;

            // 创建 Content 容器
            var content = new GameObject("Content");
            var contentRt = content.AddComponent<RectTransform>();
            contentRt.SetParent(go.transform, false);
            contentRt.pivot = contentRt.anchorMin = contentRt.anchorMax = new Vector2(0.5f, 0.5f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = rt.sizeDelta;

            // 移动子节点到 Content
            foreach (var child in children)
                child.SetParent(contentRt, false);

            var scrollRect = go.AddComponent<ScrollRect>();
            scrollRect.content = contentRt;
            scrollRect.horizontal = isHorizontal;
            scrollRect.vertical = !isHorizontal && isVertical;
        }

        bool IsEvenlySpaced(List<RectTransform> sorted, bool horizontal)
        {
            if (sorted.Count < 2) return false;
            var spacings = new List<float>();
            for (int i = 1; i < sorted.Count; i++)
            {
                float diff = horizontal
                    ? sorted[i].anchoredPosition.x - sorted[i - 1].anchoredPosition.x
                    : sorted[i - 1].anchoredPosition.y - sorted[i].anchoredPosition.y;
                spacings.Add(diff);
            }
            var avg = spacings.Average();
            return avg > 0 && spacings.All(s => Mathf.Abs(s - avg) < 2f);
        }

        #endregion

        #region Preview & Utility

        /// <summary>
        /// 将根节点的所有子节点包裹到 _Generate 容器中，使根节点结构为: _Preview + _Generate。
        /// </summary>
        void WrapChildrenInGenerate(Transform rootTransform)
        {
            var rootRt = rootTransform.GetComponent<RectTransform>();

            var generateNode = new GameObject("_Generate");
            var generateRt = generateNode.AddComponent<RectTransform>();
            generateRt.SetParent(rootTransform, false);
            generateRt.pivot = generateRt.anchorMin = generateRt.anchorMax = new Vector2(0.5f, 0.5f);
            generateRt.anchoredPosition = Vector2.zero;
            generateRt.sizeDelta = rootRt != null ? rootRt.sizeDelta : Vector2.zero;

            var childrenToMove = new List<Transform>();
            foreach (Transform child in rootTransform)
            {
                if (child != generateNode.transform)
                    childrenToMove.Add(child);
            }
            foreach (var child in childrenToMove)
                child.SetParent(generateRt, false);
        }

        void CreatePreviewNode(Transform rootNode)
        {
            var selectedImg = projectImages.Find(x => x.id == selectedImageId);
            if (selectedImg == null || string.IsNullOrEmpty(selectedImg.url)) return;
            if (string.IsNullOrEmpty(imageCacheDirPath)) return;

            var relativePath = imageCacheDirPath.StartsWith("Assets/")
                ? imageCacheDirPath.Substring("Assets/".Length)
                : imageCacheDirPath;
            var fullCacheDir = System.IO.Path.Combine(Application.dataPath, relativePath);
            if (!System.IO.Directory.Exists(fullCacheDir))
                System.IO.Directory.CreateDirectory(fullCacheDir);

            var fileName = Regex.Replace($"{selectedImg.name}.png", @"[<>:""/\\|?*]", "_");
            var assetPath = $"{imageCacheDirPath}/{fileName}";
            var fullPath = System.IO.Path.Combine(Application.dataPath,
                assetPath.StartsWith("Assets/") ? assetPath.Substring("Assets/".Length) : assetPath);

            using (var www = UnityWebRequest.Get(selectedImg.url))
            {
                if (!string.IsNullOrEmpty(lanhuCookie))
                    www.SetRequestHeader("Cookie", lanhuCookie);
                www.SendWebRequest();
                while (!www.isDone) { }
                if (www.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[蓝湖转换] 下载预览图失败: {www.error}");
                    return;
                }
                System.IO.File.WriteAllBytes(fullPath, www.downloadHandler.data);
            }

            AssetDatabase.ImportAsset(assetPath);

            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.SaveAndReimport();
            }

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
            if (sprite == null) return;

            var rootRt = rootNode.GetComponent<RectTransform>();
            var previewObj = new GameObject("_Preview");
            var previewRt = previewObj.AddComponent<RectTransform>();
            previewRt.pivot = previewRt.anchorMin = previewRt.anchorMax = new Vector2(0.5f, 0.5f);
            previewRt.sizeDelta = rootRt != null ? rootRt.sizeDelta : Vector2.zero;
            previewRt.anchoredPosition = Vector2.zero;
            previewObj.transform.SetParent(rootNode);
            previewObj.transform.SetAsFirstSibling();

            var img = previewObj.AddComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;
            img.color = Color.white;

            Debug.Log($"[蓝湖转换] 预览图已添加: {assetPath}", previewObj);
        }

        void OptimizeTransform(RectTransform trans)
        {
            var pos = trans.anchoredPosition3D;
            pos.x = Mathf.RoundToInt(pos.x);
            pos.y = Mathf.RoundToInt(pos.y);
            pos.z = Mathf.RoundToInt(pos.z);
            trans.anchoredPosition3D = pos;

            var size = trans.sizeDelta;
            size.x = Mathf.RoundToInt(size.x);
            size.y = Mathf.RoundToInt(size.y);
            trans.sizeDelta = size;

            var rot = trans.localEulerAngles;
            rot.x = Mathf.RoundToInt(rot.x);
            rot.y = Mathf.RoundToInt(rot.y);
            rot.z = Mathf.RoundToInt(rot.z);
            trans.localEulerAngles = rot;

            trans.localScale = Vector3.one;

            foreach (RectTransform item in trans)
                OptimizeTransform(item);
        }

        FontStyle GetFontStyle(string fontName)
        {
            if (fontName.Contains("Medium"))
                return FontStyle.Bold;
            return FontStyle.Normal;
        }

        static string FormatBeijingTime(string utcTimeStr)
        {
            if (string.IsNullOrEmpty(utcTimeStr)) return "-";
            if (DateTime.TryParse(utcTimeStr, null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var utcTime))
            {
                var bjTime = utcTime.AddHours(8);
                return bjTime.ToString("yy/MM/dd HH:mm");
            }
            return utcTimeStr;
        }

        bool IsImageComponent(string name)
        {
            return Regex.IsMatch(name, @"^[a-zA-Z0-9_]+$");
        }

        void SortProjectImages()
        {
            Comparison<LanhuImageItem> comparison = sortColumn switch
            {
                1 => (a, b) => string.Compare(a.create_time, b.create_time, StringComparison.Ordinal),
                2 => (a, b) => string.Compare(a.update_time, b.update_time, StringComparison.Ordinal),
                3 => (a, b) => a.sliceCount.CompareTo(b.sliceCount),
                _ => (a, b) => string.Compare(a.name, b.name, StringComparison.Ordinal),
            };
            projectImages.Sort(comparison);
            if (!sortAscending) projectImages.Reverse();
        }

        void SavePublicModules()
        {
            EditorPrefs.SetString(PublicModulesPrefsKey, string.Join("|", publicModulePaths));
        }

        void SaveFontDirs()
        {
            EditorPrefs.SetString(FontDirsPrefsKey, string.Join("|", fontDirPaths));
        }

        void SaveExternalUIDirs()
        {
            EditorPrefs.SetString(ExternalUIDirPrefsKey, string.Join("|", externalUIDirPaths));
        }

        void ResetSelection()
        {
            selectedImageId = "";
            selectedImageName = "";
        }

        #endregion

        #region Download Slices

        void StartDownloadAllSlices()
        {
            StartCoroutine(DownloadAllSlicesCoroutine());
        }

        System.Collections.IEnumerator DownloadAllSlicesCoroutine()
        {
            // 检查输出目录
            var outputDir = string.IsNullOrEmpty(spriteOutputSuffix)
                ? currentModulePath
                : System.IO.Path.Combine(currentModulePath, spriteOutputSuffix);

            if (string.IsNullOrEmpty(outputDir))
            {
                Debug.LogError("[蓝湖转换] 请先配置精灵导入目录");
                yield break;
            }
            if (!System.IO.Directory.Exists(outputDir))
                System.IO.Directory.CreateDirectory(outputDir);

            // 收集切图URL(优先用JSON中的images字段,缺失时回退DDS schema)
            var imageUrls = new List<(string name, string url)>();
            yield return CollectSlicesForDownload(imageUrls);

            if (imageUrls.Count == 0)
            {
                Debug.LogWarning("[蓝湖转换] 没有找到任何切图");
                yield break;
            }

            Debug.Log($"[蓝湖转换] 开始下载 {imageUrls.Count} 张切图到 {outputDir}");
            yield return DownloadSlicesCoroutine(imageUrls, outputDir);
        }

        /// <summary>
        /// 收集待下载的切图。优先从普通JSON的images字段获取真实URL，
        /// 若图层切图URL缺失（V1常见），则通过DDS schema补全。
        /// </summary>
        System.Collections.IEnumerator CollectSlicesForDownload(List<(string name, string url)> imageUrls)
        {
            var jsonContent = string.Empty;

            Debug.Log($"[蓝湖转换] 收集开始 importMode={importMode}, selectedImageId={selectedImageId}, jsonUrl={jsonUrl}");

            if (importMode == ImportMode.JsonUrl)
            {
                var isDirectJson = jsonUrl.Contains("SketchJSONURL");
                if (isDirectJson)
                {
                    Debug.Log("[蓝湖转换] 走直链JSON分支 HttpGet(jsonUrl)");
                    jsonContent = HttpGet(jsonUrl);
                }
                else
                {
                    if (string.IsNullOrEmpty(selectedImageId))
                    {
                        Debug.LogError("[蓝湖转换] 请先获取项目列表并选择一个界面");
                        yield break;
                    }
                    Debug.Log($"[蓝湖转换] 走image接口分支 FetchImageJsonContent({selectedImageId})");
                    jsonContent = FetchImageJsonContent(selectedImageId);
                }
            }
            else
            {
                if (string.IsNullOrEmpty(jsonFilePath))
                {
                    Debug.LogError("[蓝湖转换] 请选择JSON文件");
                    yield break;
                }
                jsonContent = System.IO.File.ReadAllText(jsonFilePath);
            }

            if (string.IsNullOrEmpty(jsonContent))
            {
                Debug.LogError("[蓝湖转换] jsonContent 为空,无法收集切图! 检查上面的请求日志");
                yield break;
            }

            // 诊断: 把原始JSON存到项目目录下,方便排查字段结构(默认关闭)
            if (DumpBoardJson)
            {
                var dumpPath = System.IO.Path.Combine(Application.dataPath, "..", "lanhu_board_dump.json");
                System.IO.File.WriteAllText(dumpPath, jsonContent);
                Debug.Log($"[蓝湖转换] 原始JSON已保存到: {System.IO.Path.GetFullPath(dumpPath)} (长度 {jsonContent.Length})");
            }

            var v1Data = JsonUtility.FromJson<DataV1.LanhuBoardData>(jsonContent);
            var v2Data = JsonUtility.FromJson<DataV2.LanhuSketchData>(jsonContent);

            if (v1Data?.board?.layers != null && v1Data.board.layers.Count > 0)
            {
                CollectImageUrlsV1(v1Data.board.layers, imageUrls);
                Debug.Log($"[蓝湖转换] V1收集到 {imageUrls.Count} 个切图项 (顶层图层 {v1Data.board.layers.Count})");
            }
            else if (v2Data?.info != null && v2Data.info.Count > 0)
            {
                CollectImageUrlsV2(v2Data.info, imageUrls);
                Debug.Log($"[蓝湖转换] V2收集到 {imageUrls.Count} 个切图项 (顶层图层 {v2Data.info.Count})");
            }
            else
            {
                Debug.LogError($"[蓝湖转换] 无法解析JSON, 内容前200字符: {jsonContent.Substring(0, Mathf.Min(200, jsonContent.Length))}");
                yield break;
            }

            // 统计有真实URL的和占位的
            int realCount = imageUrls.FindAll(x => !x.url.StartsWith("lanhu_dds://") && !x.url.StartsWith("lanhu_export://")).Count;
            int placeholderCount = imageUrls.Count - realCount;
            Debug.Log($"[蓝湖转换] 其中真实URL: {realCount} 个, 占位(需DDS补全): {placeholderCount} 个");

            // 如果存在占位URL(lanhu_dds://),说明普通JSON没有切图地址,需要从DDS schema补全
            if (placeholderCount > 0 && importMode == ImportMode.JsonUrl && !string.IsNullOrEmpty(selectedImageId))
            {
                Debug.Log("[蓝湖转换] 普通JSON缺少切图URL,尝试从DDS schema获取...");
                yield return FetchSlicesFromDdsSchema(selectedImageId, imageUrls);
            }
        }


        void CollectImageUrlsV2(List<DataV2.LanhuLayerInfo> layers, List<(string, string)> result, int depth = 0)
        {
            if (layers == null) return;
            
            foreach (var layer in layers)
            {
                if (layer.image != null && !string.IsNullOrEmpty(layer.image.imageUrl))
                {
                    var cleanName = SanitizeFileName(layer.name);
                    result.Add((cleanName, layer.image.imageUrl));
                }

                if (layer.layers != null && layer.layers.Count > 0)
                    CollectImageUrlsV2(layer.layers, result, depth + 1);
            }
        }

        void CollectImageUrlsV1(List<DataV1.LanhuLayer> layers, List<(string, string)> result, int depth = 0)
        {
            if (layers == null) return;
            
            foreach (var layer in layers)
            {
                // 优先从 images 字段获取真实切图URL(png_xxxhd 高清 / svg)
                var directUrl = layer.images?.png_xxxhd;
                if (string.IsNullOrEmpty(directUrl))
                    directUrl = layer.images?.png_xhd;
                if (string.IsNullOrEmpty(directUrl))
                    directUrl = layer.images?.png_hd;
                if (string.IsNullOrEmpty(directUrl))
                    directUrl = layer.images?.svg;

                if (!string.IsNullOrEmpty(directUrl))
                {
                    var cleanName = SanitizeFileName(layer.name);
                    result.Add((cleanName, directUrl));
                }
                else if (layer.hasExportDDSImage || layer.isSlice)
                {
                    // 没有直接URL但标记了切图,需要通过DDS schema获取,用占位符
                    var cleanName = SanitizeFileName(layer.name);
                    result.Add((cleanName, $"lanhu_dds://{layer.id}"));
                }

                if (layer.layers != null && layer.layers.Count > 0)
                    CollectImageUrlsV1(layer.layers, result, depth + 1);
            }
        }

        string SanitizeFileName(string name)
        {
            var invalid = System.IO.Path.GetInvalidFileNameChars();
            return string.Join("_", name.Split(invalid, StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.');
        }

        /// <summary>
        /// 通过 DDS schema 获取切图真实URL，替换 imageUrls 中的 lanhu_dds:// 占位符
        /// 流程: image_id -> version_id -> DDS store_schema_revise -> data_resource_url -> schema JSON
        /// </summary>
        System.Collections.IEnumerator FetchSlicesFromDdsSchema(string imageId, List<(string name, string url)> imageUrls)
        {
            // 1. 获取 version_id
            var versionId = string.Empty;
            var multiInfoUrl = $"https://lanhuapp.com/api/project/multi_info?project_id={projectId}&team_id={teamId}&img_limit=500&detach=1";
            using (var www = UnityWebRequest.Get(multiInfoUrl))
            {
                if (!string.IsNullOrEmpty(lanhuCookie))
                    www.SetRequestHeader("Cookie", lanhuCookie);
                www.SendWebRequest();
                while (!www.isDone) yield return null;

                if (www.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[蓝湖转换] 获取version_id失败: {www.error}");
                    yield break;
                }
                versionId = ExtractLatestVersion(www.downloadHandler.text, imageId);
            }

            if (string.IsNullOrEmpty(versionId))
            {
                Debug.LogError($"[蓝湖转换] 未找到 image_id={imageId} 的 latest_version");
                yield break;
            }
            Debug.Log($"[蓝湖转换] version_id: {versionId}");

            // 2. 调用 DDS store_schema_revise 获取 data_resource_url
            var schemaUrl = string.Empty;
            var reviseUrl = $"https://dds.lanhuapp.com/api/dds/image/store_schema_revise?version_id={versionId}";
            using (var www = UnityWebRequest.Get(reviseUrl))
            {
                if (!string.IsNullOrEmpty(lanhuCookie))
                    www.SetRequestHeader("Cookie", lanhuCookie);
                #pragma warning disable CS0618
                www.SetRequestHeader("Referer", "https://dds.lanhuapp.com/");
                #pragma warning restore CS0618
                www.SetRequestHeader("Authorization", "Basic dW5kZWZpbmVkOg==");
                www.SendWebRequest();
                while (!www.isDone) yield return null;

                if (www.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[蓝湖转换] DDS store_schema_revise 请求失败: {www.error}");
                    yield break;
                }

                var reviseResp = JsonUtility.FromJson<DdsReviseResponse>(www.downloadHandler.text);
                if (reviseResp == null || reviseResp.code != "00000")
                {
                    Debug.LogError($"[蓝湖转换] DDS store_schema_revise 返回错误: {www.downloadHandler.text}");
                    yield break;
                }
                schemaUrl = reviseResp.data?.data_resource_url;
            }

            if (string.IsNullOrEmpty(schemaUrl))
            {
                Debug.LogError("[蓝湖转换] DDS 未返回 data_resource_url");
                yield break;
            }
            Debug.Log($"[蓝湖转换] schema URL: {schemaUrl}");

            // 3. 下载 schema JSON
            var schemaJson = string.Empty;
            using (var www = UnityWebRequest.Get(schemaUrl))
            {
                www.SendWebRequest();
                while (!www.isDone) yield return null;

                if (www.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[蓝湖转换] 下载 schema JSON 失败: {www.error}");
                    yield break;
                }
                schemaJson = www.downloadHandler.text;
            }

            // 4. 解析 schema, 提取切图真实URL, 替换占位符
            var schemaUrls = new List<(string, string)>();
            var v1Schema = JsonUtility.FromJson<DataV1.LanhuBoardData>(schemaJson);
            if (v1Schema?.board?.layers != null && v1Schema.board.layers.Count > 0)
            {
                CollectImageUrlsV1(v1Schema.board.layers, schemaUrls);
            }
            else
            {
                var v2Schema = JsonUtility.FromJson<DataV2.LanhuSketchData>(schemaJson);
                if (v2Schema?.info != null && v2Schema.info.Count > 0)
                    CollectImageUrlsV2(v2Schema.info, schemaUrls);
            }

            // 用 schema 中带真实URL的结果替换占位符(按名称匹配)
            int replaced = 0;
            for (int i = 0; i < imageUrls.Count; i++)
            {
                if (!imageUrls[i].url.StartsWith("lanhu_dds://")) continue;

                var match = schemaUrls.Find(x => x.Item1 == imageUrls[i].name && !x.Item2.StartsWith("lanhu_dds://"));
                if (!string.IsNullOrEmpty(match.Item2))
                {
                    imageUrls[i] = (imageUrls[i].name, match.Item2);
                    replaced++;
                }
            }

            // 移除仍未找到真实URL的占位项
            imageUrls.RemoveAll(x => x.url.StartsWith("lanhu_dds://"));
            Debug.Log($"[蓝湖转换] DDS schema 补全切图URL: {replaced} 个");
        }

        /// <summary>
        /// 从 multi_info 响应中提取指定 image_id 的 latest_version
        /// </summary>
        string ExtractLatestVersion(string multiInfoJson, string imageId)
        {
            // 用正则定位 {..."id":"imageId"..."latest_version":"xxx"...} 区间
            // 因为图片对象顺序中 id 和 latest_version 同属一个对象
            var idIdx = multiInfoJson.IndexOf($"\"id\":\"{imageId}\"");
            if (idIdx < 0) return null;

            // 在该id之后查找最近的 latest_version
            var lvKey = "\"latest_version\":\"";
            var lvIdx = multiInfoJson.IndexOf(lvKey, idIdx);
            if (lvIdx < 0) return null;
            lvIdx += lvKey.Length;
            var lvEnd = multiInfoJson.IndexOf("\"", lvIdx);
            if (lvEnd <= lvIdx) return null;
            return multiInfoJson.Substring(lvIdx, lvEnd - lvIdx);
        }

        System.Collections.IEnumerator DownloadSlicesCoroutine(List<(string name, string url)> imageUrls, string outputDir)
        {
            var successCount = 0;
            var failCount = 0;

            for (var i = 0; i < imageUrls.Count; i++)
            {
                var (name, url) = imageUrls[i];

                // 跳过未能解析出真实URL的占位项
                if (url.StartsWith("lanhu_dds://") || url.StartsWith("lanhu_export://"))
                {
                    Debug.LogWarning($"[蓝湖转换] [{i + 1}/{imageUrls.Count}] 切图URL未解析,跳过: {name}");
                    failCount++;
                    continue;
                }

                // 根据URL判断扩展名
                var ext = url.Contains(".svg") ? "svg" : "png";
                var fileName = $"{name}.{ext}";
                var filePath = System.IO.Path.Combine(outputDir, fileName);

                // 如果文件已存在,跳过
                if (System.IO.File.Exists(filePath))
                {
                    Debug.Log($"[蓝湖转换] [{i + 1}/{imageUrls.Count}] 跳过已存在: {fileName}");
                    successCount++;
                    continue;
                }

                using var www = UnityWebRequest.Get(url);
                if (!string.IsNullOrEmpty(lanhuCookie))
                    www.SetRequestHeader("Cookie", lanhuCookie);
                
                // 抑制Unity关于Referer的警告,但保留Referer头(下载切图必需)
                #pragma warning disable CS0618
                www.SetRequestHeader("Referer", "https://lanhuapp.com/");
                #pragma warning restore CS0618
                
                www.SendWebRequest();
                
                while (!www.isDone)
                {
                    yield return null;
                }

                if (www.result == UnityWebRequest.Result.Success)
                {
                    try
                    {
                        System.IO.File.WriteAllBytes(filePath, www.downloadHandler.data);
                        successCount++;
                        Debug.Log($"[蓝湖转换] [{i + 1}/{imageUrls.Count}] 下载成功: {fileName}");
                    }
                    catch (System.Exception e)
                    {
                        failCount++;
                        Debug.LogError($"[蓝湖转换] [{i + 1}/{imageUrls.Count}] 保存失败 {fileName}: {e.Message}");
                    }
                }
                else
                {
                    failCount++;
                    Debug.LogError($"[蓝湖转换] [{i + 1}/{imageUrls.Count}] 下载失败 {fileName}: {www.error}");
                }
            }

            AssetDatabase.Refresh();
            Debug.Log($"[蓝湖转换] 切图下载完成! 成功: {successCount}, 失败: {failCount}");
        }

        void StartCoroutine(System.Collections.IEnumerator routine)
        {
            _coroutineStack.Clear();
            _coroutineStack.Push(routine);
            EditorApplication.update -= UpdateCoroutine;
            EditorApplication.update += UpdateCoroutine;
        }

        void UpdateCoroutine()
        {
            if (_coroutineStack.Count == 0)
            {
                EditorApplication.update -= UpdateCoroutine;
                return;
            }

            var current = _coroutineStack.Peek();
            bool moved;
            try
            {
                moved = current.MoveNext();
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[蓝湖转换] 协程异常: {e}");
                _coroutineStack.Clear();
                EditorApplication.update -= UpdateCoroutine;
                return;
            }

            if (!moved)
            {
                _coroutineStack.Pop();
                return;
            }

            // yield return 子协程时压栈优先执行(支持嵌套协程)
            if (current.Current is System.Collections.IEnumerator child)
                _coroutineStack.Push(child);
        }
        
        /// <summary>
        /// 获取当前选中的图片
        /// </summary>
        LanhuImageItem GetSelectedImage()
        {
            if (!string.IsNullOrEmpty(selectedImageId))
                return projectImages.Find(x => x.id == selectedImageId);
            return null;
        }

        #endregion

        #region Lanhu API

        string HttpGet(string url, bool logFailure = true)
        {
            using var www = UnityWebRequest.Get(url);
            ConfigureLanhuRequest(www);
            www.SendWebRequest();
            while (!www.isDone) { }
            if (www.result != UnityWebRequest.Result.Success)
            {
                if (logFailure)
                    Debug.LogError($"[蓝湖转换] 请求失败: {url}\n{www.error}  full: {www.url}");
                return null;
            }
            Debug.Log($"[蓝湖转换] 请求成功: url: {www.url}");
            
            return www.downloadHandler.text;
        }

        void ConfigureLanhuRequest(UnityWebRequest request)
        {
            if (!string.IsNullOrEmpty(lanhuCookie))
                request.SetRequestHeader("Cookie", lanhuCookie);
            request.SetRequestHeader("Accept", "application/json, text/plain, */*");
#pragma warning disable CS0618
            request.SetRequestHeader("Referer", "https://lanhuapp.com/");
#pragma warning restore CS0618
        }

        string ParseProjectId(string url)
        {
            var match = Regex.Match(url, @"[?&](?:pid|project_id)=([^&#]+)");
            if (match.Success) return match.Groups[1].Value;
            return null;
        }

        string ParseImageId(string url)
        {
            var match = Regex.Match(url, @"[?&](?:image_id)=([^&#]+)");
            if (match.Success) return match.Groups[1].Value;
            return null;
        }

        void FetchProjectInfo()
        {
            projectId = ParseProjectId(jsonUrl);
            if (string.IsNullOrEmpty(projectId))
            {
                Debug.LogError("[蓝湖转换] 无法从URL中解析出 project_id");
                return;
            }

            var teamsJson = HttpGet("https://lanhuapp.com/api/account/user_teams");
            if (teamsJson == null) return;

            var teamsResp = JsonUtility.FromJson<LanhuApiTeamsResponse>(teamsJson);
            if (teamsResp?.result == null || teamsResp.result.Count == 0)
            {
                Debug.LogError("[蓝湖转换] 获取团队信息失败，请检查 Cookie 是否有效");
                return;
            }
            LanhuApiMultiInfoResponse infoResp = null;
            foreach (var team in teamsResp.result)
            {
                var infoUrl = $"https://lanhuapp.com/api/project/multi_info?project_id={projectId}&team_id={team.id}&img_limit=500&detach=1";
                var infoJson = HttpGet(infoUrl, false);
                if (infoJson == null) continue;

                var candidate = JsonUtility.FromJson<LanhuApiMultiInfoResponse>(infoJson);
                if (candidate?.result?.images == null) continue;

                teamId = team.id;
                infoResp = candidate;
                break;
            }

            if (infoResp?.result?.images == null)
            {
                Debug.LogError("[蓝湖转换] 获取项目图片列表失败：该项目不属于当前账号的任何团队，或蓝湖拒绝了访问");
                return;
            }

            projectImages = infoResp.result.images;
            SortProjectImages();
            projectImages.ForEach(x => x.name = x.name.Replace("\n", string.Empty).Replace("\r", string.Empty));
            ResetSelection();

            imageId = ParseImageId(jsonUrl);
            if (!string.IsNullOrEmpty(imageId))
            {
                for (var i = 0; i < projectImages.Count; i++)
                {
                    if (projectImages[i].id == imageId)
                    {
                        selectedImageId = projectImages[i].id;
                        selectedImageName = projectImages[i].name;
                        imageListScrollPos.y = i * EditorGUIUtility.singleLineHeight;
                        StartPreviewDownload(projectImages[i]);
                        break;
                    }
                }
            }

            Debug.Log($"[蓝湖转换] 获取成功，共 {projectImages.Count} 个界面");
        }

        string FetchImageJsonContent(string imgId)
        {
            var detailUrl = $"https://lanhuapp.com/api/project/image?dds_status=1&image_id={imgId}&team_id={teamId}&project_id={projectId}";
            var detailJson = HttpGet(detailUrl);
            if (detailJson == null) return null;

            var detailResp = JsonUtility.FromJson<LanhuApiImageResponse>(detailJson);
            var jsonDataUrl = detailResp?.result?.versions?[0]?.json_url;
            if (string.IsNullOrEmpty(jsonDataUrl))
            {
                Debug.LogError("[蓝湖转换] 未获取到 json_url");
                return null;
            }

            var content = HttpGet(jsonDataUrl);
            if (content == null) return null;

            var isV2 = jsonDataUrl.Contains("SketchJSONURL");
            Debug.Log($"[蓝湖转换] 数据版本: {(isV2 ? "v2" : "v1")}");

            return content;
        }

        #endregion

        #region AI Post-Processing (MenuItem for UnityMCP)

        /// <summary>
        /// 查找场景中最近生成的蓝湖 UI 根节点。
        /// </summary>
        static GameObject FindLatestGeneratedUIRoot()
        {
            var canvas = GameObject.Find("Canvas");
            if (canvas == null) return null;

            GameObject lastNonSystem = null;
            foreach (Transform child in canvas.transform)
            {
                if (child.name == "_Preview") continue;
                lastNonSystem = child.gameObject;
            }
            return lastNonSystem;
        }

        static void BatchOptimizeTransforms(GameObject root)
        {
            if (root == null) return;
            var count = 0;
            OptimizeRecursive(root.transform, ref count);
            Debug.Log($"[蓝湖AI] Transform 优化完成, 处理 {count} 个节点");
        }

        static void OptimizeRecursive(Transform trans, ref int count)
        {
            count++;
            if (trans is RectTransform rt)
            {
                var pos = rt.anchoredPosition3D;
                pos.x = Mathf.RoundToInt(pos.x);
                pos.y = Mathf.RoundToInt(pos.y);
                pos.z = Mathf.RoundToInt(pos.z);
                rt.anchoredPosition3D = pos;

                var size = rt.sizeDelta;
                size.x = Mathf.RoundToInt(size.x);
                size.y = Mathf.RoundToInt(size.y);
                rt.sizeDelta = size;

                var rot = rt.localEulerAngles;
                rot.x = Mathf.RoundToInt(rot.x);
                rot.y = Mathf.RoundToInt(rot.y);
                rot.z = Mathf.RoundToInt(rot.z);
                rt.localEulerAngles = rot;
            }
            trans.localScale = Vector3.one;

            foreach (Transform child in trans)
                OptimizeRecursive(child, ref count);
        }

        static void ApplyMissingBindings(GameObject root, LanhuComponentBindingConfig config)
        {
            if (root == null || config == null) return;
            var bindCount = 0;
            ApplyBindingsRecursive(root.transform, config, ref bindCount);
            Debug.Log($"[蓝湖AI] 组件绑定完成, 新增 {bindCount} 个组件");
        }

        static void ApplyBindingsRecursive(Transform trans, LanhuComponentBindingConfig config, ref int bindCount)
        {
            var types = config.ResolveComponentTypes(trans.name);
            foreach (var type in types)
            {
                if (trans.GetComponent(type) != null) continue;
                var comp = trans.gameObject.AddComponent(type);
                bindCount++;
                if (comp is Selectable selectable && trans.TryGetComponent<Graphic>(out var graphic))
                    selectable.targetGraphic = graphic;
            }
            foreach (Transform child in trans)
                ApplyBindingsRecursive(child, config, ref bindCount);
        }

        static string SaveUIPrefab(GameObject root, string prefabDir, string prefabName)
        {
            if (root == null) return null;
            if (!prefabDir.StartsWith("Assets/"))
                prefabDir = "Assets/" + prefabDir;

            var fullDir = System.IO.Path.Combine(Application.dataPath, prefabDir.Substring("Assets/".Length));
            if (!System.IO.Directory.Exists(fullDir))
                System.IO.Directory.CreateDirectory(fullDir);

            var prefabPath = $"{prefabDir}/{prefabName}.prefab";
            prefabPath = AssetDatabase.GenerateUniqueAssetPath(prefabPath);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Debug.Log($"[蓝湖AI] Prefab 已保存: {prefabPath}", root);
            return prefabPath;
        }

        static string GenerateUIReport(GameObject root)
        {
            if (root == null) return "null";

            int total = 0, imgCount = 0, txtCount = 0, btnCount = 0, scrollCount = 0, emptyCount = 0, maxDepth = 0;

            void Traverse(Transform t, int depth)
            {
                total++;
                maxDepth = Mathf.Max(maxDepth, depth);
                bool hasVisual = false;
                if (t.TryGetComponent<Image>(out _)) { imgCount++; hasVisual = true; }
                if (t.TryGetComponent<TextMeshProUGUI>(out _)) { txtCount++; hasVisual = true; }
                if (t.TryGetComponent<Button>(out _)) { btnCount++; hasVisual = true; }
                if (t.TryGetComponent<ScrollRect>(out _)) { scrollCount++; hasVisual = true; }
                if (!hasVisual && t.childCount == 0 && t.name != "_Generate")
                    emptyCount++;
                foreach (Transform child in t)
                    Traverse(child, depth + 1);
            }

            Traverse(root.transform, 0);
            return $"=== UI报告: {root.name} ===\n" +
                   $"节点: {total} | Image: {imgCount} | Text: {txtCount} | Button: {btnCount}\n" +
                   $"ScrollRect: {scrollCount} | 空节点: {emptyCount} | 深度: {maxDepth}";
        }

        public static void FullPostProcess()
        {
            var root = FindLatestGeneratedUIRoot();
            if (root == null) { Debug.LogWarning("[蓝湖AI] 未找到已生成的 UI 根节点"); return; }

            BatchOptimizeTransforms(root);

            var configGuid = EditorPrefs.GetString("LanhuImporter_BindingConfig", "");
            if (!string.IsNullOrEmpty(configGuid))
            {
                var configPath = AssetDatabase.GUIDToAssetPath(configGuid);
                var config = AssetDatabase.LoadAssetAtPath<LanhuComponentBindingConfig>(configPath);
                if (config != null) ApplyMissingBindings(root, config);
            }

            var category = EditorPrefs.GetString("LanhuImporter_Category", "Main");
            var viewName = EditorPrefs.GetString("LanhuImporter_ViewName", "");
            if (string.IsNullOrEmpty(viewName)) viewName = root.name;
            var path = SaveUIPrefabAtPath(root, string.Format(LanhuImporterConfig.UIPrefabOutputDirTemplate, category) + "/" + viewName + ".prefab");
            EditorUtility.SetDirty(root);
            AssetDatabase.SaveAssets();

            var report = GenerateUIReport(root);
            Debug.Log(report);
            Debug.Log($"[蓝湖AI] 一键后处理完成! Prefab: {path}");
        }

        public static void BatchOptimizeTransform()
        {
            var root = FindLatestGeneratedUIRoot();
            if (root == null) { Debug.LogWarning("[蓝湖AI] 未找到已生成的 UI 根节点"); return; }
            BatchOptimizeTransforms(root);
            EditorUtility.SetDirty(root);
        }

        public static void ReapplyBindings()
        {
            var root = FindLatestGeneratedUIRoot();
            if (root == null) { Debug.LogWarning("[蓝湖AI] 未找到已生成的 UI 根节点"); return; }

            var configGuid = EditorPrefs.GetString("LanhuImporter_BindingConfig", "");
            if (string.IsNullOrEmpty(configGuid)) { Debug.LogWarning("[蓝湖AI] 未配置组件绑定规则"); return; }

            var configPath = AssetDatabase.GUIDToAssetPath(configGuid);
            var config = AssetDatabase.LoadAssetAtPath<LanhuComponentBindingConfig>(configPath);
            if (config == null) { Debug.LogWarning("[蓝湖AI] 无法加载组件绑定配置"); return; }

            ApplyMissingBindings(root, config);
            EditorUtility.SetDirty(root);
        }

        public static void SaveAsPrefab()
        {
            var root = FindLatestGeneratedUIRoot();
            if (root == null) { Debug.LogWarning("[蓝湖AI] 未找到已生成的 UI 根节点"); return; }

            var category = EditorPrefs.GetString("LanhuImporter_Category", "Main");
            var viewName = EditorPrefs.GetString("LanhuImporter_ViewName", "");
            if (string.IsNullOrEmpty(viewName)) viewName = root.name;
            var path = SaveUIPrefabAtPath(root, string.Format(LanhuImporterConfig.UIPrefabOutputDirTemplate, category) + "/" + viewName + ".prefab");
            if (!string.IsNullOrEmpty(path))
                EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<GameObject>(path));
        }

        public static void GenerateReport()
        {
            var root = FindLatestGeneratedUIRoot();
            if (root == null) { Debug.LogWarning("[蓝湖AI] 未找到已生成的 UI 根节点"); return; }
            Debug.Log(GenerateUIReport(root));
        }

        // ─── 层级4: 端到端管线 ───

        public static void PipelineFromFile()
        {
            var path = EditorUtility.OpenFilePanel("选择设计稿 JSON", "", "json");
            if (string.IsNullOrEmpty(path)) return;

            var json = System.IO.File.ReadAllText(path);
            if (string.IsNullOrEmpty(json)) return;

            var viewName = EditorPrefs.GetString("LanhuImporter_ViewName", "UIView");
            var category = EditorPrefs.GetString("LanhuImporter_Category", "Main");

            // 1. 解析 & 创建 UI
            var result = LanhuPipeline.CreateUIFromDesignJson(json);
            if (!result.Success)
            {
                Debug.LogError($"[Pipeline] 失败: {result.Error}");
                return;
            }

            // 2. 后处理: Transform + 绑定 + Prefab
            BatchOptimizeTransforms(result.RootObject);

            var configGuid = EditorPrefs.GetString("LanhuImporter_BindingConfig", "");
            if (!string.IsNullOrEmpty(configGuid))
            {
                var configPath = AssetDatabase.GUIDToAssetPath(configGuid);
                var config = AssetDatabase.LoadAssetAtPath<LanhuComponentBindingConfig>(configPath);
                if (config != null) ApplyMissingBindings(result.RootObject, config);
            }

            // 3. 生成代码
            var codeResult = LanhuPipeline.GenerateUICode(viewName, category, result.RootObject);
            var prefabPath = codeResult.Success ? codeResult.PrefabPath
                : string.Format(LanhuImporterConfig.UIPrefabOutputDirTemplate, category) + "/" + viewName + ".prefab";
            SaveUIPrefabAtPath(result.RootObject, prefabPath);
            EditorUtility.SetDirty(result.RootObject);
            AssetDatabase.SaveAssets();

            Debug.Log($"=== 端到端管线完成 ===\n" +
                     $"设计: {result.Summary.RootName} ({result.Summary.FormatVersion})\n" +
                     $"节点: {result.CreatedNodes} (Image:{result.ImageNodes} Text:{result.TextNodes})\n" +
                     $"脚本: {(codeResult.Success ? codeResult.ScriptPath : "未生成")}\n" +
                     $"Prefab: {prefabPath}");
        }

        #endregion
    }

    public enum ImportMode
    {
        JsonUrl,
        JsonFile
    }

    #region API Response Models

    [Serializable]
    public class LanhuApiTeamsResponse
    {
        public List<LanhuTeamInfo> result;
    }

    [Serializable]
    public class LanhuTeamInfo
    {
        public string id;
        public string name;
    }

    [Serializable]
    public class LanhuApiMultiInfoResponse
    {
        public LanhuMultiInfoResult result;
    }

    [Serializable]
    public class LanhuMultiInfoResult
    {
        public List<LanhuImageItem> images;
    }

    [Serializable]
    public class LanhuImageItem
    {
        public string id;
        public string name;
        public string url;
        public string create_time;
        public string update_time;
        public string latest_version; // DDS schema 需要的 version_id
        [NonSerialized] public int sliceCount = -1; // 切图数量(-1表示未统计)
    }

    [Serializable]
    public class LanhuApiImageResponse
    {
        public LanhuImageDetailResult result;
    }

    [Serializable]
    public class LanhuImageDetailResult
    {
        public List<LanhuVersionInfo> versions;
    }

    [Serializable]
    public class LanhuVersionInfo
    {
        public string json_url;
    }

    [Serializable]
    public class DdsReviseResponse
    {
        public string code;
        public string msg;
        public DdsReviseData data;
    }

    [Serializable]
    public class DdsReviseData
    {
        public string data_resource_url;
    }

    #endregion
}

namespace Lanhu.DataV2
{
    [Serializable]
    public class LanhuSketchData
    {
        public bool flow;
        public string url_md5;
        public bool isMergeData;
        public string md5;
        public string json_md5;
        public string type;
        public string ArtboardID;
        public string plVersion;
        public object sketchVersion;
        public string device;
        public float ArtboardScale;
        public List<LanhuLayerInfo> info;
    }

    [Serializable]
    public class LanhuLayerInfo
    {
        public string id;
        public string name;
        public string parentID;
        public float left;
        public float top;
        public float width;
        public float height;
        public string type;
        public bool isVisible;
        public List<LanhuLayerInfo> layers;
        public bool isFlippedHorizontal;
        public bool isFlippedVertical;
        public int blendMode;
        public float opacity;
        public float rotation;
        public bool exportable;
        public bool hasExportDDSImage;
        public LanhuImageInfo image;
        public LanhuFontInfo font;
        public List<LanhuFillStyle> fills;
        [NonSerialized] public bool isRoot;
        [NonSerialized] public List<LanhuLayerInfo> children = new();
    }

    [Serializable]
    public class LanhuFrame
    {
        public float x;
        public float y;
        public float width;
        public float height;
    }

    [Serializable]
    public class LanhuImageInfo
    {
        public int isNew;
        public LanhuSize size;
        public string imageUrl;
    }

    [Serializable]
    public class LanhuSize
    {
        public float width;
        public float height;
    }

    [Serializable]
    public class LanhuFontInfo
    {
        public float size;
        public string displayName;
        public string content;
        public List<LanhuTextStyle> styles;
    }

    [Serializable]
    public class LanhuTextStyle
    {
        public LanhuColorInfo color;
        public string content;
        public string font;
        public int alignment;
    }

    [Serializable]
    public class LanhuFillStyle
    {
        public LanhuColorInfo color;
        public LanhuGradientInfo gradient;
        public string type;
        public int fillType;
        public float opacity;
        public bool isEnabled;
    }

    [Serializable]
    public class LanhuGradientInfo
    {
        public List<LanhuGradientColorStop> colorStops;
        public string type;
        public int gradientType;
        public LanhuGradientPoint from;
        public LanhuGradientPoint to;
        public float elipseLength;
    }

    [Serializable]
    public class LanhuGradientColorStop
    {
        public float position;
        public LanhuColorInfo color;
    }

    [Serializable]
    public class LanhuGradientPoint
    {
        public float x;
        public float y;
    }

    [Serializable]
    public class LanhuColorInfo
    {
        public string value;
        public float r;
        public float g;
        public float b;
        public float a;

        public static implicit operator Color(LanhuColorInfo info)
        {
            return ParseRgba(info.value);
        }

        static Color ParseRgba(string rgbaString)
        {
            if (string.IsNullOrEmpty(rgbaString)) return Color.white;

            var match = Regex.Match(rgbaString, @"rgba\((\d+),(\d+),(\d+),([\d\.]+)\)");
            if (match.Success)
            {
                var r = float.Parse(match.Groups[1].Value) / 255f;
                var g = float.Parse(match.Groups[2].Value) / 255f;
                var b = float.Parse(match.Groups[3].Value) / 255f;
                var a = float.Parse(match.Groups[4].Value);
                return new Color(r, g, b, a);
            }
            return Color.white;
        }
    }
}

namespace Lanhu.DataV1
{
    [Serializable]
    public class LanhuBoardData
    {
        public LanhuBoard board;
    }

    [Serializable]
    public class LanhuBoard
    {
        public int id;
        public int index;
        public string type;
        public string name;
        public bool visible;
        public bool clipped;
        public bool generatorSettings;
        public LanhuArtboard artboard;
        public List<LanhuLayer> layers;
    }

    [Serializable]
    public class LanhuArtboard
    {
        public LanhuRect artboardRect;
    }

    [Serializable]
    public class LanhuRect
    {
        public float top;
        public float left;
        public float bottom;
        public float right;
    }

    [Serializable]
    public class LanhuLayer
    {
        public int id;
        public string type;
        public string name;
        public bool visible;
        public bool clipped;
        public bool generatorSettings;
        public float width;
        public float height;
        public float top;
        public float left;
        public bool text;
        public LanhuTextInfo textInfo;
        public LanhuSmartObject smartObject;
        public bool isAsset;
        public bool isSlice;
        public LanhuRect _orgBounds;
        public LanhuRealFrame realFrame;
        public LanhuDdsImages ddsImages;
        public LanhuLayerImages images; // DDS schema 中的切图真实URL(png_xxxhd/svg)
        public bool hasExportDDSImage;
        public List<LanhuLayer> layers;
        public List<DataV2.LanhuFillStyle> fills;
    }

    [Serializable]
    public class LanhuLayerImages
    {
        public string png_xxxhd; // 高清PNG切图URL
        public string png_xhd;
        public string png_hd;
        public string svg;       // SVG切图URL
    }

    [Serializable]
    public class LanhuTextInfo
    {
        public string text;
        public LanhuColorRGB color;
        public float size;
        public string fontPostScriptName;
        public bool bold;
        public bool italic;
        public string justification;
        public float leading;
        public List<LanhuTextStyleRange> textStyleRange;
        public string fontName;
        public string fontStyleName;
        public string antiAlias;
        public LanhuRect bounds;
        public LanhuRect boundingBox;
    }

    [Serializable]
    public class LanhuColorRGB
    {
        public int r;
        public int g;
        public int b;

        public static implicit operator Color(LanhuColorRGB c)
        {
            if (c == null) return Color.white;
            return new Color(c.r / 255f, c.g / 255f, c.b / 255f, 1f);
        }
    }

    [Serializable]
    public class LanhuTextStyleRange
    {
        public int from;
        public int to;
        public LanhuTextStyle textStyle;
    }

    [Serializable]
    public class LanhuTextStyle
    {
        public string fontName;
        public string fontStyleName;
        public float size;
        public string fontPostScriptName;
        public bool autoLeading;
        public float impliedFontSize;
        public float impliedLeading;
        public float impliedBaselineShift;
        public bool contextualLigatures;
        public LanhuColorNamed color;
        public float leading;
    }

    [Serializable]
    public class LanhuColorNamed
    {
        public int red;
        public int green;
        public int blue;

        public static implicit operator Color(LanhuColorNamed c)
        {
            if (c == null) return Color.white;
            return new Color(c.red / 255f, c.green / 255f, c.blue / 255f, 1f);
        }
    }

    [Serializable]
    public class LanhuSmartObject
    {
        public string ID;
        public string placed;
        public int crop;
        public int antiAliasType;
        public int type;
        public List<float> transform;
        public int comp;
    }

    [Serializable]
    public class LanhuRealFrame
    {
        public float left;
        public float top;
        public float width;
        public float height;
    }

    [Serializable]
    public class LanhuDdsImages
    {
        public string orgUrl;
        public string @base;
    }
}
