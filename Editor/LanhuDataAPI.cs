#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace Lanhu
{
    /// <summary>
    /// 蓝湖数据 API —— 静态工具类，提供设计稿 JSON 拉取与解析能力。
    /// 层级3: 解耦数据获取，暴露给 AI 驱动创建。
    /// </summary>
    public static class LanhuDataAPI
    {
        #region Public API

        /// <summary>
        /// 从蓝湖 URL 拉取完整的设计稿 JSON。
        /// 如果指定 imageId 参数则优先使用，否则从 URL 解析。
        /// </summary>
        public static string FetchDesignJson(string lanhuUrl, string cookie, string imageId = null)
        {
            var projectId = ParseUrlParam(lanhuUrl, @"[?&](?:pid|project_id)=([^&#]+)");
            if (string.IsNullOrEmpty(imageId))
                imageId = ParseUrlParam(lanhuUrl, @"[?&](?:image_id)=([^&#]+)");

            if (string.IsNullOrEmpty(projectId))
            {
                Debug.LogError("[LanhuDataAPI] 无法从 URL 解析 project_id");
                return null;
            }

            // 1. 获取 team_id
            var teamsJson = HttpGet("https://lanhuapp.com/api/account/user_teams", cookie);
            if (teamsJson == null) return null;

            var teamsResp = JsonUtility.FromJson<LanhuApiTeamsResponse>(teamsJson);
            if (teamsResp?.result == null || teamsResp.result.Count == 0)
            {
                Debug.LogError("[LanhuDataAPI] 获取团队信息失败");
                return null;
            }
            // 2. 查找项目实际所属团队。蓝湖会对错误的 team_id 返回 418，
            // 不能假设用户团队列表的第一项就是当前项目所在团队。
            string teamId = null;
            string detailJson = null;
            if (string.IsNullOrEmpty(imageId))
            {
                foreach (var team in teamsResp.result)
                {
                    var infoUrl = $"https://lanhuapp.com/api/project/multi_info?project_id={projectId}&team_id={team.id}&img_limit=1&detach=1";
                    var infoJson = HttpGet(infoUrl, cookie, false);
                    if (infoJson == null) continue;

                    var infoResp = JsonUtility.FromJson<LanhuApiMultiInfoResponse>(infoJson);
                    if (infoResp?.result?.images == null || infoResp.result.images.Count == 0) continue;

                    teamId = team.id;
                    imageId = infoResp.result.images[0].id;
                    break;
                }
            }
            else
            {
                foreach (var team in teamsResp.result)
                {
                    var detailUrl = $"https://lanhuapp.com/api/project/image?dds_status=1&image_id={imageId}&team_id={team.id}&project_id={projectId}";
                    var candidateJson = HttpGet(detailUrl, cookie, false);
                    if (candidateJson == null) continue;

                    var candidate = JsonUtility.FromJson<LanhuApiImageResponse>(candidateJson);
                    if (candidate?.result?.versions == null || candidate.result.versions.Count == 0 ||
                        string.IsNullOrEmpty(candidate.result.versions[0].json_url)) continue;

                    teamId = team.id;
                    detailJson = candidateJson;
                    break;
                }
            }

            if (string.IsNullOrEmpty(teamId))
            {
                Debug.LogError("[LanhuDataAPI] 无法访问项目：该项目不属于当前账号的任何团队，或蓝湖拒绝了访问");
                return null;
            }

            // 3. 获取设计稿 JSON
            if (detailJson == null)
            {
                var detailUrl = $"https://lanhuapp.com/api/project/image?dds_status=1&image_id={imageId}&team_id={teamId}&project_id={projectId}";
                detailJson = HttpGet(detailUrl, cookie);
                if (detailJson == null) return null;
            }

            var detailResp = JsonUtility.FromJson<LanhuApiImageResponse>(detailJson);
            var jsonDataUrl = detailResp?.result?.versions?[0]?.json_url;
            if (string.IsNullOrEmpty(jsonDataUrl))
            {
                Debug.LogError("[LanhuDataAPI] 未获取到 json_url");
                return null;
            }

            var content = HttpGet(jsonDataUrl, cookie);
            if (content != null)
            {
                Debug.Log($"[LanhuDataAPI] 设计稿 JSON 获取成功, {content.Length} 字节");
            }
            return content;
        }

        /// <summary>
        /// 从本地 JSON 文件读取设计稿数据。
        /// </summary>
        public static string LoadDesignJsonFromFile(string filePath)
        {
            if (!System.IO.File.Exists(filePath))
            {
                Debug.LogError($"[LanhuDataAPI] 文件不存在: {filePath}");
                return null;
            }
            var content = System.IO.File.ReadAllText(filePath);
            Debug.Log($"[LanhuDataAPI] 本地 JSON 读取成功, {content.Length} 字节");
            return content;
        }

        /// <summary>
        /// 解析设计稿 JSON，返回结构化摘要（供 AI 分析）。
        /// 自动识别 V1(PSD) / V2(Sketch) 格式。
        /// </summary>
        public static DesignSummary ParseDesignSummary(string jsonContent)
        {
            if (string.IsNullOrEmpty(jsonContent)) return null;

            // 尝试 V1 格式 (LanhuBoardData)
            var v1Data = JsonUtility.FromJson<DataV1.LanhuBoardData>(jsonContent);
            if (v1Data?.board?.layers != null && v1Data.board.layers.Count > 0)
            {
                return ParseV1Summary(v1Data);
            }

            // 尝试 V2 格式 (LanhuSketchData)
            var v2Data = JsonUtility.FromJson<DataV2.LanhuSketchData>(jsonContent);
            if (v2Data?.info != null && v2Data.info.Count > 0)
            {
                return ParseV2Summary(v2Data);
            }

            Debug.LogError("[LanhuDataAPI] 无法解析 JSON 格式");
            return null;
        }

        /// <summary>
        /// 获取设计稿中的图层树文本描述（供 AI 理解设计结构）。
        /// </summary>
        public static string GetLayerTreeText(string jsonContent)
        {
            var summary = ParseDesignSummary(jsonContent);
            if (summary == null) return "parse error";

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"=== 设计稿: {summary.RootName} ===");
            sb.AppendLine($"画布: {summary.Width} x {summary.Height} | 格式: {summary.FormatVersion}");
            sb.AppendLine($"总图层数: {summary.TotalLayers} | 最大深度: {summary.MaxDepth}");
            sb.AppendLine($"文本图层: {summary.TextLayerCount} | 图片图层: {summary.ImageLayerCount}");
            sb.AppendLine();
            sb.AppendLine("--- 图层树 ---");

            foreach (var layer in summary.FlattenedLayers)
            {
                var indent = new string(' ', layer.Depth * 2);
                var typeTag = layer.IsText ? "[T]" : layer.IsImage ? "[I]" : "[ ]";
                var size = $"{layer.Width}x{layer.Height}";
                sb.AppendLine($"{indent}{typeTag} {layer.Name} ({layer.PositionX},{layer.PositionY} {size})");
            }

            return sb.ToString();
        }

        #endregion

        #region Parsing

        public class LayerNode
        {
            public string Name;
            public bool IsText;
            public bool IsImage;
            public float Width;
            public float Height;
            public float PositionX;
            public float PositionY;
            public int Depth;
        }

        static DesignSummary ParseV1Summary(DataV1.LanhuBoardData data)
        {
            var board = data.board;
            var artRect = board.artboard.artboardRect;
            var summary = new DesignSummary
            {
                FormatVersion = "v1(PSD)",
                RootName = board.name,
                Width = artRect.right - artRect.left,
                Height = artRect.bottom - artRect.top
            };

            var layers = new List<LayerNode>();
            int maxDepth = 0;
            TraverseV1Layers(board.layers, 0, ref layers, ref maxDepth);

            summary.TotalLayers = layers.Count;
            summary.MaxDepth = maxDepth;
            summary.TextLayerCount = layers.FindAll(l => l.IsText).Count;
            summary.ImageLayerCount = layers.FindAll(l => l.IsImage).Count;
            summary.FlattenedLayers = layers;
            return summary;
        }

        static DesignSummary ParseV2Summary(DataV2.LanhuSketchData data)
        {
            var summary = new DesignSummary
            {
                FormatVersion = "v2(Sketch)"
            };

            // 查找根节点
            var map = new Dictionary<string, DataV2.LanhuLayerInfo>();
            foreach (var item in data.info)
                map[item.id] = item;

            DataV2.LanhuLayerInfo rootData = null;
            foreach (var item in data.info)
            {
                if (string.IsNullOrEmpty(item.parentID) || !map.ContainsKey(item.parentID))
                {
                    item.isRoot = true;
                    rootData = item;
                }
                else
                {
                    map[item.parentID].children.Add(item);
                }
            }

            if (rootData == null) return null;

            summary.RootName = rootData.name;
            summary.Width = rootData.width;
            summary.Height = rootData.height;

            var layers = new List<LayerNode>();
            int maxDepth = 0;
            TraverseV2Layers(rootData, 0, ref layers, ref maxDepth);

            summary.TotalLayers = layers.Count;
            summary.MaxDepth = maxDepth;
            summary.TextLayerCount = layers.FindAll(l => l.IsText).Count;
            summary.ImageLayerCount = layers.FindAll(l => l.IsImage).Count;
            summary.FlattenedLayers = layers;
            return summary;
        }

        static void TraverseV1Layers(List<DataV1.LanhuLayer> layers, int depth, ref List<LayerNode> result, ref int maxDepth)
        {
            maxDepth = Mathf.Max(maxDepth, depth);
            foreach (var layer in layers)
            {
                var node = new LayerNode
                {
                    Name = layer.name,
                    IsText = layer.type == "textLayer",
                    IsImage = !string.IsNullOrEmpty(layer.name) && Regex.IsMatch(layer.name, @"^[a-zA-Z0-9_]+$"),
                    Width = layer.width,
                    Height = layer.height,
                    PositionX = layer.left,
                    PositionY = layer.top,
                    Depth = depth
                };
                result.Add(node);
                if (layer.layers != null)
                    TraverseV1Layers(layer.layers, depth + 1, ref result, ref maxDepth);
            }
        }

        static void TraverseV2Layers(DataV2.LanhuLayerInfo info, int depth, ref List<LayerNode> result, ref int maxDepth)
        {
            maxDepth = Mathf.Max(maxDepth, depth);
            var node = new LayerNode
            {
                Name = info.name,
                IsText = info.type == "text",
                IsImage = !string.IsNullOrEmpty(info.name) && Regex.IsMatch(info.name, @"^[a-zA-Z0-9_]+$"),
                Width = info.width,
                Height = info.height,
                PositionX = info.left,
                PositionY = info.top,
                Depth = depth
            };
            result.Add(node);
            if (info.children != null)
            {
                foreach (var child in info.children)
                    TraverseV2Layers(child, depth + 1, ref result, ref maxDepth);
            }
        }

        #endregion

        #region HTTP & URL

        static string HttpGet(string url, string cookie, bool logFailure = true)
        {
            using var www = UnityWebRequest.Get(url);
            if (!string.IsNullOrEmpty(cookie))
                www.SetRequestHeader("Cookie", cookie);
            www.SetRequestHeader("Accept", "application/json, text/plain, */*");
#pragma warning disable CS0618
            www.SetRequestHeader("Referer", "https://lanhuapp.com/");
#pragma warning restore CS0618

            var req = www.SendWebRequest();
            while (!req.isDone) { }

            if (www.result != UnityWebRequest.Result.Success)
            {
                if (logFailure)
                    Debug.LogError($"[LanhuDataAPI] 请求失败: {url}\n{www.error}");
                return null;
            }
            return www.downloadHandler.text;
        }

        static string ParseUrlParam(string url, string pattern)
        {
            var match = Regex.Match(url, pattern);
            return match.Success ? match.Groups[1].Value : null;
        }

        #endregion
    }

    /// <summary>
    /// 设计稿结构化摘要 —— 供 AI 分析的结构化输出。
    /// </summary>
    [Serializable]
    public class DesignSummary
    {
        public string FormatVersion;
        public string RootName;
        public float Width;
        public float Height;
        public int TotalLayers;
        public int MaxDepth;
        public int TextLayerCount;
        public int ImageLayerCount;
        public List<LanhuDataAPI.LayerNode> FlattenedLayers;
    }
}
#endif
