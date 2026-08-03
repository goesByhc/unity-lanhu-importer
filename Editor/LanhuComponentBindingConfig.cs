using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Sirenix.OdinInspector;

namespace Lanhu
{
    /// <summary>
    /// 命名匹配模式
    /// </summary>
    public enum NameMatchMode
    {
        Contains,   // 图层名包含关键字(子串匹配)
        Prefix,     // 图层名以关键字开头
        Suffix,     // 图层名以关键字结尾
        Regex,      // 关键字作为正则表达式匹配
    }

    /// <summary>
    /// 单条命名->脚本绑定规则。一个命名规则可挂载多个脚本。
    /// </summary>
    [Serializable]
    public class LanhuComponentBinding
    {
        [HorizontalGroup("row", 0.25f), HideLabel, LabelText("关键字")]
        [Tooltip("用于匹配图层名的关键字")]
        public string keyword;

        [HorizontalGroup("row", 0.25f), HideLabel, LabelText("匹配模式")]
        public NameMatchMode matchMode = NameMatchMode.Contains;

        [HorizontalGroup("row", 0.15f), HideLabel, LabelText("忽略大小写")]
        public bool ignoreCase = true;

        [Tooltip("命中后挂载的脚本组件(可多个)。脚本必须继承自 Component")]
        [ListDrawerSettings(ShowFoldout = false)]
        public List<MonoScript> components = new();
    }

    /// <summary>
    /// 蓝湖转换工具的命名->组件绑定配置。
    /// 转换时按图层名匹配规则，自动挂载对应脚本组件。
    /// </summary>
    [CreateAssetMenu(fileName = "LanhuComponentBindingConfig", menuName = "Lanhu/组件绑定配置")]
    public class LanhuComponentBindingConfig : ScriptableObject
    {
        [InfoBox("按图层名匹配规则，自动挂载对应脚本。一个规则可挂多个脚本，从上到下依次匹配，可叠加挂载。")]
        [ListDrawerSettings(ShowFoldout = true)]
        public List<LanhuComponentBinding> bindings = new();

        /// <summary>
        /// 根据图层名收集所有命中规则的脚本类型(去重)
        /// </summary>
        public List<Type> ResolveComponentTypes(string layerName)
        {
            var result = new List<Type>();
            if (string.IsNullOrEmpty(layerName)) return result;

            foreach (var binding in bindings)
            {
                if (!IsMatch(layerName, binding)) continue;

                foreach (var mono in binding.components)
                {
                    if (mono == null) continue;
                    var type = mono.GetClass();
                    if (type == null) continue;
                    if (!typeof(Component).IsAssignableFrom(type)) continue;
                    if (!result.Contains(type)) result.Add(type);
                }
            }
            return result;
        }

        static bool IsMatch(string layerName, LanhuComponentBinding binding)
        {
            if (string.IsNullOrEmpty(binding.keyword)) return false;

            var comparison = binding.ignoreCase
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            switch (binding.matchMode)
            {
                case NameMatchMode.Contains:
                    return layerName.IndexOf(binding.keyword, comparison) >= 0;
                case NameMatchMode.Prefix:
                    return layerName.StartsWith(binding.keyword, comparison);
                case NameMatchMode.Suffix:
                    return layerName.EndsWith(binding.keyword, comparison);
                case NameMatchMode.Regex:
                    var options = binding.ignoreCase
                        ? System.Text.RegularExpressions.RegexOptions.IgnoreCase
                        : System.Text.RegularExpressions.RegexOptions.None;
                    return System.Text.RegularExpressions.Regex.IsMatch(layerName, binding.keyword, options);
                default:
                    return false;
            }
        }
    }
}
