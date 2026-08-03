#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using MCPForUnity.Editor.Helpers;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
namespace MCPForUnity.Editor.Tools
{
    /// <summary>
    /// 蓝湖 AI 后处理工具 —— 供 AI 通过 execute_custom_tool 调用。
    /// 层级2: 批量精调属性、自动绑定脚本、保存 Prefab、生成结构报告。
    /// 层级3(预留): 直接传入 JSON 数据创建 UI。
    /// </summary>
    [McpForUnityTool("lanhu_ai_postprocess", AutoRegister = true)]
    public static class LanhuAITool
    {
        /// <summary>
        /// 入口: action 驱动路由
        /// - "find_root"     → 查找最近生成的 UI 根节点 ID
        /// - "optimize"      → 批量优化 Transform
        /// - "bind_components" → 重新执行组件绑定
        /// - "save_prefab"   → 保存为 Prefab
        /// - "report"        → 生成结构报告
        /// - "full_process"  → 一键后处理(优化+绑定+Prefab+报告)
        /// </summary>
        public static object HandleCommand(JObject @params)
        {
            var action = @params["action"]?.ToString() ?? "full_process";
            var prefabDir = @params["prefab_dir"]?.ToString() ?? "Assets/Prefabs/UI";
            var prefabName = @params["prefab_name"]?.ToString();

            switch (action)
            {
                case "find_root":
                    return FindRoot();
                case "optimize":
                    return Optimize(@params);
                case "bind_components":
                    return BindComponents(@params);
                case "save_prefab":
                    return SavePrefab(@params, prefabDir, prefabName);
                case "report":
                    return Report(@params);
                case "full_process":
                    return FullProcess(prefabDir, prefabName);
                case "fetch_and_create":
                    return FetchAndCreate(@params);
                case "set_viewname":
                    return SetViewName(@params);
                default:
                    return new ErrorResponse($"Unknown action: {action}. Valid: find_root, optimize, bind_components, save_prefab, report, full_process, fetch_and_create, set_viewname");
            }
        }

        // ─── 查处 UI 根节点 ───

        static object FindRoot()
        {
            var root = FindLatestGeneratedUIRoot();
            if (root == null)
                return new ErrorResponse("未找到已生成的蓝湖 UI 根节点。请先在蓝湖转换器窗口中生成 UI。");

            return new
            {
                success = true,
                message = $"找到 UI 根节点: {root.name}",
                data = new
                {
                    instance_id = root.GetInstanceID(),
                    name = root.name,
                    child_count = root.transform.childCount,
                    path = GetGameObjectPath(root)
                }
            };
        }

        // ─── 设实 ViewName ───

        static object SetViewName(JObject @params)
        {
            var viewName = @params["view_name"]?.ToString();
            var category = @params["category"]?.ToString() ?? "Main";
            if (string.IsNullOrEmpty(viewName))
                return new ErrorResponse("view_name is required. Usage: {action:'set_viewname', view_name:'SupplyShopView', category:'Main'}");

            var validCategories = new HashSet<string> { "Main", "Battle", "Common", "Login" };
            if (!validCategories.Contains(category))
                return new ErrorResponse($"Invalid category '{category}'. Must be one of: {string.Join(", ", validCategories)}");

            EditorPrefs.SetString("LanhuImporter_ViewName", viewName);
            EditorPrefs.SetString("LanhuImporter_Category", category);
            Debug.Log($"[LanhuAI] ViewName set to: {viewName}, category: {category}");
            return new SuccessResponse($"ViewName={viewName}, category={category}");
        }

        // ─── 优化 Transform ───

        static object Optimize(JObject @params)
        {
            var root = GetRootFromParams(@params);
            if (root == null) return FindRootError();

            int count = 0;
            OptimizeRecursive(root.transform, ref count);
            EditorUtility.SetDirty(root);

            return new SuccessResponse($"Transform 优化完成, 处理 {count} 个节点");
        }

        // ─── 组件绑定 ───

        static object BindComponents(JObject @params)
        {
            var root = GetRootFromParams(@params);
            if (root == null) return FindRootError();

            var configGuid = EditorPrefs.GetString("LanhuImporter_BindingConfig", "");
            if (string.IsNullOrEmpty(configGuid))
                return new ErrorResponse("未配置组件绑定规则。请在 蓝湖转换器 → 路径配置 中设置。");

            var configPath = AssetDatabase.GUIDToAssetPath(configGuid);
            var config = AssetDatabase.LoadAssetAtPath<ScriptableObject>(configPath);
            if (config == null)
                return new ErrorResponse($"无法加载绑定配置: {configPath}");

            // 通过反射调用 ResolveComponentTypes (跨 assembly)
            var resolveMethod = config.GetType().GetMethod("ResolveComponentTypes");
            if (resolveMethod == null)
                return new ErrorResponse("绑定配置缺少 ResolveComponentTypes 方法");

            int bindCount = 0;
            ApplyBindingsRecursive(root.transform, config, resolveMethod, ref bindCount);
            EditorUtility.SetDirty(root);

            return new SuccessResponse($"组件绑定完成, 新增 {bindCount} 个组件");
        }

        // ─── 保存 Prefab ───

        static object SavePrefab(JObject @params, string prefabDir, string prefabName)
        {
            var root = GetRootFromParams(@params);
            if (root == null) return FindRootError();

            if (string.IsNullOrEmpty(prefabName))
                prefabName = root.name;

            if (!prefabDir.StartsWith("Assets/"))
                prefabDir = "Assets/" + prefabDir;

            var fullDir = System.IO.Path.Combine(Application.dataPath, prefabDir.Substring("Assets/".Length));
            if (!System.IO.Directory.Exists(fullDir))
                System.IO.Directory.CreateDirectory(fullDir);

            var prefabPath = $"{prefabDir}/{prefabName}.prefab";
            prefabPath = AssetDatabase.GenerateUniqueAssetPath(prefabPath);
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);

            return new
            {
                success = true,
                message = $"Prefab 已保存: {prefabPath}",
                data = new
                {
                    path = prefabPath,
                    guid = AssetDatabase.AssetPathToGUID(prefabPath)
                }
            };
        }

        // ─── 结构报告 ───

        static object Report(JObject @params)
        {
            var root = GetRootFromParams(@params);
            if (root == null) return FindRootError();

            var report = GenerateUIReport(root);
            return new SuccessResponse(report);
        }

        // ─── 一键后处理 ───

        static object FullProcess(string prefabDir, string prefabName)
        {
            var root = FindLatestGeneratedUIRoot();
            if (root == null) return FindRootError();

            // 1. 优化
            int count = 0;
            OptimizeRecursive(root.transform, ref count);

            // 2. 绑定
            int bindCount = 0;
            var configGuid = EditorPrefs.GetString("LanhuImporter_BindingConfig", "");
            if (!string.IsNullOrEmpty(configGuid))
            {
                var configPath = AssetDatabase.GUIDToAssetPath(configGuid);
                var config = AssetDatabase.LoadAssetAtPath<ScriptableObject>(configPath);
                if (config != null)
                {
                    var resolveMethod = config.GetType().GetMethod("ResolveComponentTypes");
                    if (resolveMethod != null)
                        ApplyBindingsRecursive(root.transform, config, resolveMethod, ref bindCount);
                }
            }

            // 3. Prefab
            if (string.IsNullOrEmpty(prefabName))
                prefabName = root.name;
            if (!prefabDir.StartsWith("Assets/"))
                prefabDir = "Assets/" + prefabDir;
            var fullDir = System.IO.Path.Combine(Application.dataPath, prefabDir.Substring("Assets/".Length));
            if (!System.IO.Directory.Exists(fullDir))
                System.IO.Directory.CreateDirectory(fullDir);
            var prefabPath = $"{prefabDir}/{prefabName}.prefab";
            prefabPath = AssetDatabase.GenerateUniqueAssetPath(prefabPath);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);

            EditorUtility.SetDirty(root);
            AssetDatabase.SaveAssets();

            var report = GenerateUIReport(root);

            return new
            {
                success = true,
                message = "一键后处理完成",
                data = new
                {
                    optimized_nodes = count,
                    bound_components = bindCount,
                    prefab_path = prefabPath,
                    report = report
                }
            };
        }

        // ─── 拉取蓝湖设计稿并创建 UI（通过反射调用 Lanhu 命名空间的方法） ───

        static object FetchAndCreate(JObject @params)
        {
            var scaleFactor = @params["scale_factor"] != null ? @params["scale_factor"].ToObject<float>() : 1f;
            var prefabDir = @params["prefab_dir"]?.ToString() ?? "Assets/Prefabs/UI";
            var prefabName = @params["prefab_name"]?.ToString();

            var session = EditorPrefs.GetString("LanhuImporter_Session", "");
            var userToken = EditorPrefs.GetString("LanhuImporter_UserToken", "");
            var lastUrl = @params["lanhu_url"]?.ToString() ?? EditorPrefs.GetString("LanhuImporter_LastURL", "");

            if (string.IsNullOrEmpty(session) && string.IsNullOrEmpty(userToken))
                return new ErrorResponse("缺少蓝湖认证信息。请在转换器窗口中先保存 Cookie。");

            var cookie = $"session={session};user_token={userToken}";

            // 通过反射调用 LanhuDataAPI (在 Plugins/Editor 下，编译到 Assembly-CSharp-Editor-firstpass)
            var lanhuType = System.Reflection.Assembly.Load("Assembly-CSharp-Editor-firstpass")?.GetType("Lanhu.LanhuDataAPI");
            if (lanhuType == null)
                return new ErrorResponse("找不到 Lanhu.LanhuDataAPI，请确保 LanhuDataAPI.cs 已编译。");

            string jsonContent;
            var localPath = @params["json_file_path"]?.ToString();
            if (!string.IsNullOrEmpty(localPath))
            {
                if (!System.IO.File.Exists(localPath))
                    return new ErrorResponse($"JSON 文件不存在: {localPath}");
                var loadMethod = lanhuType.GetMethod("LoadDesignJsonFromFile");
                jsonContent = (string)loadMethod.Invoke(null, new object[] { localPath });
            }
            else if (!string.IsNullOrEmpty(lastUrl))
            {
                Debug.Log($"[LanhuAI] 开始拉取设计稿: {lastUrl}");
                var fetchMethod = lanhuType.GetMethod("FetchDesignJson");
                jsonContent = (string)fetchMethod.Invoke(null, new object[] { lastUrl, cookie, null });
                if (string.IsNullOrEmpty(jsonContent))
                    return new ErrorResponse("拉取设计稿 JSON 失败。请检查 Cookie 是否有效。");
            }
            else
            {
                return new ErrorResponse("缺少蓝湖 URL 或 JSON 文件路径。请传入 lanhu_url 或 json_file_path 参数。");
            }

            // 解析图层树
            var treeMethod = lanhuType.GetMethod("GetLayerTreeText");
            var layerTree = (string)treeMethod.Invoke(null, new object[] { jsonContent });
            Debug.Log(layerTree);

            // 调用 LanhuPipeline.CreateUIFromDesignJson (也在 Plugins/Editor → Assembly-CSharp-Editor-firstpass)
            var pipelineType = System.Reflection.Assembly.Load("Assembly-CSharp-Editor-firstpass")?.GetType("Lanhu.LanhuPipeline");
            if (pipelineType == null)
                return new ErrorResponse("找不到 Lanhu.LanhuPipeline。");

            var createMethod = pipelineType.GetMethod("CreateUIFromDesignJson");
            var resultObj = createMethod.Invoke(null, new object[] { jsonContent, scaleFactor });
            if (resultObj == null)
                return new ErrorResponse("UI 创建返回 null。");

            // 读取 PipelineResult 字段 (都是 public field)
            var resultType = resultObj.GetType();
            var success = (bool)resultType.GetField("Success").GetValue(resultObj);
            if (!success)
            {
                var error = (string)resultType.GetField("Error").GetValue(resultObj);
                return new ErrorResponse($"UI 创建失败: {error}");
            }

            var rootObject = (GameObject)resultType.GetField("RootObject").GetValue(resultObj);
            var createdNodes = (int)resultType.GetField("CreatedNodes").GetValue(resultObj);
            var imageNodes = (int)resultType.GetField("ImageNodes").GetValue(resultObj);
            var textNodes = (int)resultType.GetField("TextNodes").GetValue(resultObj);

            var summaryObj = resultType.GetField("Summary").GetValue(resultObj);
            var summaryType = summaryObj.GetType();
            var designName = (string)summaryType.GetField("RootName").GetValue(summaryObj);
            var formatVersion = (string)summaryType.GetField("FormatVersion").GetValue(summaryObj);
            var designWidth = (float)summaryType.GetField("Width").GetValue(summaryObj);
            var designHeight = (float)summaryType.GetField("Height").GetValue(summaryObj);

            // 后处理
            int optCount = 0;
            OptimizeTransformsRecursive(rootObject.transform, ref optCount);

            int bindCount = 0;
            var configGuid = EditorPrefs.GetString("LanhuImporter_BindingConfig", "");
            if (!string.IsNullOrEmpty(configGuid))
            {
                var configPath = AssetDatabase.GUIDToAssetPath(configGuid);
                var config = AssetDatabase.LoadAssetAtPath<ScriptableObject>(configPath);
                if (config != null)
                {
                    var resolveMethod = config.GetType().GetMethod("ResolveComponentTypes");
                    if (resolveMethod != null)
                        ApplyBindingsRecursive(rootObject.transform, config, resolveMethod, ref bindCount);
                }
            }

            // 保存 Prefab
            if (string.IsNullOrEmpty(prefabName))
                prefabName = rootObject.name;
            if (!prefabDir.StartsWith("Assets/"))
                prefabDir = "Assets/" + prefabDir;
            var fullDir = System.IO.Path.Combine(Application.dataPath, prefabDir.Substring("Assets/".Length));
            if (!System.IO.Directory.Exists(fullDir))
                System.IO.Directory.CreateDirectory(fullDir);
            var prefabPath = $"{prefabDir}/{prefabName}.prefab";
            prefabPath = AssetDatabase.GenerateUniqueAssetPath(prefabPath);
            PrefabUtility.SaveAsPrefabAsset(rootObject, prefabPath);

            EditorUtility.SetDirty(rootObject);
            AssetDatabase.SaveAssets();

            return new
            {
                success = true,
                message = "Fetch & Create 完成",
                data = new
                {
                    design_name = designName,
                    format = formatVersion,
                    canvas_size = $"{designWidth}x{designHeight}",
                    created_nodes = createdNodes,
                    image_nodes = imageNodes,
                    text_nodes = textNodes,
                    optimized_nodes = optCount,
                    bound_components = bindCount,
                    prefab_path = prefabPath,
                    layer_tree = layerTree
                }
            };
        }

        static void OptimizeTransformsRecursive(Transform trans, ref int count)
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
                OptimizeTransformsRecursive(child, ref count);
        }

        // ─── 辅助方法 ───

        static GameObject GetRootFromParams(JObject @params)
        {
            var instanceIdStr = @params["instance_id"]?.ToString();
            if (!string.IsNullOrEmpty(instanceIdStr) && int.TryParse(instanceIdStr, out int id))
            {
                var obj = EditorUtility.InstanceIDToObject(id) as GameObject;
                if (obj != null) return obj;
            }
            return FindLatestGeneratedUIRoot();
        }

        static object FindRootError()
        {
            return new ErrorResponse("未找到已生成的 UI 根节点。请先在蓝湖转换器窗口中生成 UI，或传入 instance_id 参数。");
        }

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

        static string GetGameObjectPath(GameObject go)
        {
            var path = go.name;
            var parent = go.transform.parent;
            while (parent != null)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }
            return path;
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

        static void ApplyBindingsRecursive(Transform trans, ScriptableObject config, System.Reflection.MethodInfo resolveMethod, ref int bindCount)
        {
            var types = resolveMethod.Invoke(config, new object[] { trans.name }) as System.Collections.Generic.List<Type>;
            if (types != null)
            {
                foreach (var type in types)
                {
                    if (trans.GetComponent(type) != null) continue;
                    var comp = trans.gameObject.AddComponent(type);
                    bindCount++;
                    if (comp is Selectable selectable && trans.TryGetComponent<Graphic>(out var graphic))
                        selectable.targetGraphic = graphic;
                }
            }
            foreach (Transform child in trans)
                ApplyBindingsRecursive(child, config, resolveMethod, ref bindCount);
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
                if (t.GetComponent("TextMeshProUGUI") != null) { txtCount++; hasVisual = true; }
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
    }
}
#endif
