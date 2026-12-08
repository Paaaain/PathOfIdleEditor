using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace PathOfIdleEditor;

internal static class GameIconService
{
    internal static string CleanDescription(string? text) =>
        Regex.Replace((text ?? "").Replace("<br>", "\n").Replace("<br/>", "\n"), "<[^>]+>", "");

    internal static void Add(Dictionary<string, IconDefinition> icons, string key, int size = 64)
    {
        if (!icons.ContainsKey(key))
            icons.Add(key, Read(key, size));
    }

    internal static IconDefinition Read(string key, int size = 64)
    {
        var sprite = string.IsNullOrWhiteSpace(key) ? null : Game.resMgr?.GetSprite(key);
        if (sprite == null)
        {
            var warning = $"游戏未提供图标：{key}";
            Plugin.Log.LogWarning(warning);
            return new IconDefinition { IconKey = key, IconWarning = warning };
        }

        var texture = sprite.texture;
        var rect = sprite.textureRect;
        var scale = size / Math.Max(rect.width, rect.height);
        var width = Math.Max(1, (int)Math.Round(rect.width * scale));
        var height = Math.Max(1, (int)Math.Round(rect.height * scale));
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
        Texture2D? readable = null;
        try
        {
            // GPU 裁剪兼容不可读的图集纹理；不修改游戏原有纹理或渲染目标。
            Graphics.Blit(texture, target,
                new Vector2(rect.width / texture.width, rect.height / texture.height),
                new Vector2(rect.x / texture.width, rect.y / texture.height));
            RenderTexture.active = target;
            readable = new Texture2D(width, height, TextureFormat.RGBA32, false);
            readable.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            readable.Apply();
            return new IconDefinition
            {
                IconKey = key,
                IconBase64 = Convert.ToBase64String(ImageConversion.EncodeToPNG(readable).ToArray())
            };
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            if (readable != null)
                UnityEngine.Object.Destroy(readable);
        }
    }
}
