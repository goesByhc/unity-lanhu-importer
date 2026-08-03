#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Lanhu
{
    /// <summary>
    /// 蓝湖端到端管线 —— 层级4: 设计稿→分析→创建→脚本→验证 全闭环。
    /// </summary>
    public static class LanhuPipeline
    {
        /// <summary>
        /// 从设计稿 JSON 创建完整 UI 层级。
        /// 自动识别 V1/V2 格式，创建 Canvas→根节点→全部子节点。
        /// </summary>
        public static PipelineResult CreateUIFromDesignJson(string jsonContent, float scaleFactor = 1f)
        {
            var result = new PipelineResult();
            if (string.IsNullOrEmpty(jsonContent))
            {
                result.Error = "jsonContent is empty";
                return result;
            }

            // 解析摘要
            var summary = LanhuDataAPI.ParseDesignSummary(jsonContent);
            if (summary == null)
            {
                result.Error = "Failed to parse design JSON";
                return result;
            }

            result.Summary = summary;
            Debug.Log($"[LanhuPipeline] 设计稿: {summary.RootName} ({summary.Width}x{summary.Height}), {summary.TotalLayers} 层");

            // 确保场景中有 Canvas
            var canvas = GameObject.Find("Canvas");
            if (canvas == null)
            {
                canvas = new GameObject("Canvas");
                canvas.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.AddComponent<CanvasScaler>();
                canvas.AddComponent<GraphicRaycaster>();
            }
            var canvasTransform = canvas.transform as RectTransform;

            // 创建 UI 根节点
            var rootObj = new GameObject($"[Generated]{summary.RootName}");
            var rootRt = rootObj.AddComponent<RectTransform>();
            rootRt.pivot = rootRt.anchorMin = rootRt.anchorMax = new Vector2(0.5f, 0.5f);
            rootRt.sizeDelta = new Vector2(summary.Width * scaleFactor, summary.Height * scaleFactor);
            rootRt.anchoredPosition = Vector2.zero;
            rootObj.transform.SetParent(canvasTransform, false);

            // 解析完整 V1/V2 数据并创建子节点
            var v1Data = JsonUtility.FromJson<DataV1.LanhuBoardData>(jsonContent);
            if (v1Data?.board?.layers != null && v1Data.board.layers.Count > 0)
            {
                // 反转遍历：蓝湖数据中 layers 从顶层到底层排列，需要倒序创建以匹配 Unity 渲染顺序
                for (int i = v1Data.board.layers.Count - 1; i >= 0; i--)
                    CreateLayerNodeV1(v1Data.board.layers[i], rootObj.transform, scaleFactor, summary.Width, summary.Height, ref result);
            }
            else
            {
                var v2Data = JsonUtility.FromJson<DataV2.LanhuSketchData>(jsonContent);
                if (v2Data?.info != null)
                {
                    var map = new Dictionary<string, DataV2.LanhuLayerInfo>();
                    foreach (var item in v2Data.info) map[item.id] = item;

                    foreach (var item in v2Data.info)
                    {
                        if (string.IsNullOrEmpty(item.parentID) || !map.ContainsKey(item.parentID))
                        {
                            // 反转遍历 children，保持前后层级正确
                            for (int i = item.children.Count - 1; i >= 0; i--)
                                CreateLayerNodeV2(item.children[i], rootObj.transform, scaleFactor, summary.Width, summary.Height, ref result);
                            break;
                        }
                    }
                }
            }

            result.RootObject = rootObj;
            result.Success = true;

            // 输出结构报告
            Debug.Log($"[LanhuPipeline] UI 创建完成: {result.CreatedNodes} 节点, {result.ImageNodes} Image, {result.TextNodes} Text");
            return result;
        }

        static void CreateLayerNodeV1(DataV1.LanhuLayer layer, Transform parent, float scale,
            float rootW, float rootH, ref PipelineResult result)
        {
            var go = new GameObject(layer.name);
            var rt = go.AddComponent<RectTransform>();
            rt.pivot = rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(layer.width * scale, layer.height * scale);

            var posX = (layer.left * scale) + (layer.width * scale / 2f) - (rootW * scale / 2f);
            var posY = (rootH * scale / 2f) - (layer.top * scale) - (layer.height * scale / 2f);
            rt.anchoredPosition = new Vector2(posX, posY);
            go.transform.SetParent(parent, false);

            result.CreatedNodes++;

            if (layer.type == "textLayer") AddTextComponent(go);
            else if (IsImageLike(layer.name))
            {
                AddImageComponent(go);
                result.ImageNodes++;
            }

            if (layer.layers != null)
            {
                for (int i = layer.layers.Count - 1; i >= 0; i--)
                    CreateLayerNodeV1(layer.layers[i], go.transform, scale, rootW, rootH, ref result);
            }
        }

        static void CreateLayerNodeV2(DataV2.LanhuLayerInfo info, Transform parent, float scale,
            float rootW, float rootH, ref PipelineResult result)
        {
            var go = new GameObject(info.name);
            var rt = go.AddComponent<RectTransform>();
            rt.pivot = rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(info.width * scale, info.height * scale);

            var posX = (info.left * scale) + (info.width * scale / 2f) - (rootW * scale / 2f);
            var posY = (rootH * scale / 2f) - (info.top * scale) - (info.height * scale / 2f);
            rt.anchoredPosition = new Vector2(posX, posY);
            go.transform.SetParent(parent, false);

            result.CreatedNodes++;

            if (info.type == "text") AddTextComponent(go);
            else if (IsImageLike(info.name))
            {
                AddImageComponent(go);
                result.ImageNodes++;
            }

            if (info.children != null)
            {
                for (int i = info.children.Count - 1; i >= 0; i--)
                    CreateLayerNodeV2(info.children[i], go.transform, scale, rootW, rootH, ref result);
            }
        }

        static void AddTextComponent(GameObject go)
        {
            // 使用实际的 TMP 类型（反射查找，避免程序集依赖）
            var tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            if (tmpType != null)
            {
                var tmp = go.AddComponent(tmpType);
                // 设置基本属性
                tmpType.GetProperty("text")?.SetValue(tmp, go.name);
                tmpType.GetProperty("fontSize")?.SetValue(tmp, 14f);
                tmpType.GetProperty("raycastTarget")?.SetValue(tmp, false);
            }
        }

        static void AddImageComponent(GameObject go)
        {
            var img = go.AddComponent<Image>();
            img.raycastTarget = true;

            var sprite = SearchSprite(go.name);
            if (sprite != null)
            {
                img.sprite = sprite;
                if (sprite.border != Vector4.zero)
                    img.type = Image.Type.Sliced;
            }
        }

        static Sprite SearchSprite(string spriteName)
        {
            if (string.IsNullOrEmpty(spriteName)) return null;
            var cleanName = Regex.Replace(spriteName, @"[^a-zA-Z0-9_]", "");
            if (string.IsNullOrEmpty(cleanName)) return null;

            var guids = AssetDatabase.FindAssets($"{cleanName} t:Sprite");
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (sprite != null && sprite.name.Equals(cleanName, StringComparison.OrdinalIgnoreCase))
                    return sprite;
            }
            return null;
        }

        static bool IsImageLike(string name) =>
            !string.IsNullOrEmpty(name) && Regex.IsMatch(name, @"^[a-zA-Z0-9_]+$");

        /// <summary>
        /// 生成 UI 代码文件。
        /// </summary>
        /// <param name="viewName">英文 PascalCase 视图名（如"SupplyShopView"）</param>
        /// <param name="category">分类目录（Main/Battle/Common/Login）</param>
        /// <param name="rootObject">生成的 UI 根节点</param>
        public static ScriptGenResult GenerateUICode(string viewName, string category, GameObject rootObject)
        {
            var result = new ScriptGenResult();
            if (string.IsNullOrEmpty(viewName) || rootObject == null)
            {
                result.Error = "viewName or rootObject is null";
                return result;
            }

            var namespaceSuffix = category == "Main" ? "MainView" : category;
            var ns = string.Format(LanhuImporterConfig.UIViewNamespaceTemplate, namespaceSuffix);
            var scriptDir = string.Format(LanhuImporterConfig.UIScriptOutputDirTemplate, namespaceSuffix, viewName);
            var scriptPath = $"{scriptDir}/{viewName}.cs";
            var prefabPath = string.Format(LanhuImporterConfig.UIPrefabOutputDirTemplate, category) + "/" + viewName + ".prefab";

            // 收集所有需要声明的 public UI 字段
            var fields = new System.Text.StringBuilder();
            var closeBindings = new System.Text.StringBuilder();
            CollectUIFields(rootObject.transform, fields, closeBindings);

            var code = $@"
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace {ns}
{{
    public class {viewName} : MonoBehaviour
    {{
{fields}
        public class ViewModel
        {{
        }}

        private void Start()
        {{
{closeBindings}
        }}

        private void OnCloseBtnClick()
        {{
            // Close the panel (implement as needed)
        }}

        private void OnDestroy()
        {{
            // auto-generated unbind
        }}
    }}
}}";

            // 写入文件
            var fullDir = System.IO.Path.Combine(Application.dataPath, scriptDir.Substring("Assets/".Length));
            if (!System.IO.Directory.Exists(fullDir))
                System.IO.Directory.CreateDirectory(fullDir);
            System.IO.File.WriteAllText(scriptPath, code);

            AssetDatabase.ImportAsset(scriptPath);

            result.ScriptPath = scriptPath;
            result.PrefabPath = prefabPath;
            result.ViewName = viewName;
            result.Success = true;

            Debug.Log($"[LanhuPipeline] UI 代码已生成: {scriptPath}");
            return result;
        }

        static void CollectUIFields(Transform trans, System.Text.StringBuilder fields, System.Text.StringBuilder closeBindings)
        {
            var usedNames = new HashSet<string>();
            CollectUIFieldsRecursive(trans, trans, fields, closeBindings, usedNames);
        }

        static void CollectUIFieldsRecursive(Transform root, Transform current,
            System.Text.StringBuilder fields, System.Text.StringBuilder closeBindings,
            HashSet<string> usedNames)
        {
            foreach (Transform child in current)
            {
                var baseName = SanitizeFieldName(child.name);
                bool hasButton = child.TryGetComponent<Button>(out _);
                bool hasImage = child.TryGetComponent<Image>(out _);
                bool hasTMP = child.TryGetComponent<TMPro.TextMeshProUGUI>(out _);
                bool hasComponent = hasButton || hasImage || hasTMP;

                // 只收集有组件且名字有意义的节点
                if (!string.IsNullOrEmpty(baseName) && hasComponent)
                {
                    var name = baseName;
                    int dedupeIndex = 1;
                    while (!usedNames.Add(name))
                        name = $"{baseName}{++dedupeIndex}";

                    if (hasButton)
                    {
                        fields.AppendLine($"        public Button {name};");
                        if (name.ToLower().Contains("close"))
                            closeBindings.AppendLine($"            if ({name} != null) {name}.onClick.AddListener(OnCloseBtnClick);");
                    }
                    else if (hasTMP)
                    {
                        fields.AppendLine($"        public TextMeshProUGUI {name};");
                    }
                    else if (hasImage)
                    {
                        fields.AppendLine($"        public Image {name};");
                    }
                }

                // 递归遍历子节点
                if (child.childCount > 0)
                    CollectUIFieldsRecursive(root, child, fields, closeBindings, usedNames);
            }
        }

        static string SanitizeFieldName(string layerName)
        {
            if (string.IsNullOrEmpty(layerName)) return null;
            // 提取 ASCII 字母；数字和下划线保留
            var clean = Regex.Replace(layerName, @"[^a-zA-Z0-9_]", "");
            if (string.IsNullOrEmpty(clean)) return null;
            // 去掉首尾下划线
            clean = clean.Trim('_');
            if (string.IsNullOrEmpty(clean)) return null;
            // 必须包含至少一个字母，纯数字/纯下划线无意义
            if (!Regex.IsMatch(clean, @"[a-zA-Z]")) return null;
            // 数字开头加前缀
            if (char.IsDigit(clean[0]))
                clean = "n" + clean;
            // 下划线分段 PascalCase
            var parts = clean.Split('_');
            var sb = new System.Text.StringBuilder();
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

    public class PipelineResult
    {
        public bool Success;
        public string Error;
        public DesignSummary Summary;
        public GameObject RootObject;
        public int CreatedNodes;
        public int ImageNodes;
        public int TextNodes;
    }

    public class ScriptGenResult
    {
        public bool Success;
        public string Error;
        public string ScriptPath;
        public string PrefabPath;
        public string ViewName;
    }
}
#endif
