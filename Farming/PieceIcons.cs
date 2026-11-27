using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace LetItGrow.Farming
{
    // Loads the Farm Silo/Scarecrow build-menu icons - separate 2D art embedded as plain PNGs, not
    // derived from the 3D meshes, so the build menu reads cleanly regardless of the in-world model's
    // state (which was still being fixed - see FarmAssetBundle.TryDressMesh - when these were made).
    public static class PieceIcons
    {
        // ImageConversion.LoadImage, bound by exact signature via reflection. Not paranoia: the
        // module also declares ReadOnlySpan overloads, and merely compiling `ImageConversion.
        // LoadImage(tex, bytes)` makes the compiler consider them - which fails CS0518 on net48,
        // where Span does not exist. Same fix as BarrkUI/Chat/EmoteRenderer.cs.
        private static readonly MethodInfo LoadImageMethod =
            typeof(ImageConversion).GetMethod("LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) })
            ?? typeof(ImageConversion).GetMethod("LoadImage", new[] { typeof(Texture2D), typeof(byte[]) });

        private static bool LoadImage(Texture2D tex, byte[] bytes)
        {
            if (LoadImageMethod == null)
            {
                return false;
            }

            object[] args = LoadImageMethod.GetParameters().Length == 3
                ? new object[] { tex, bytes, false }
                : new object[] { tex, bytes };

            return (bool)LoadImageMethod.Invoke(null, args);
        }

        public static Sprite Load(string logicalName)
        {
            try
            {
                Assembly assembly = Assembly.GetExecutingAssembly();
                string resourceName = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(logicalName));
                if (resourceName == null)
                {
                    return null;
                }

                byte[] bytes;
                using (Stream stream = assembly.GetManifestResourceStream(resourceName))
                using (MemoryStream buffer = new MemoryStream())
                {
                    stream.CopyTo(buffer);
                    bytes = buffer.ToArray();
                }

                Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!LoadImage(texture, bytes))
                {
                    return null;
                }

                return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            }
            catch
            {
                // A missing/bad icon should never break piece registration - the donor's own icon
                // (or none) is a fine fallback.
                return null;
            }
        }
    }
}
