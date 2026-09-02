using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace EternalStew
{
    public sealed class EsTextureSource : ITexPositionSource
    {
        private readonly ICoreClientAPI capi;
        private readonly ITexPositionSource blockTextureSource;
        private TextureAtlasPosition currentTexturePosition;

        public string CurrentTextureCode { get; private set; }

        public string CurrentTextureName { get; private set; }

        public EsTextureSource(ICoreClientAPI capi, Block textureSourceBlock)
        {
            this.capi = capi;
            blockTextureSource = capi.Tesselator.GetTextureSource(textureSourceBlock);
        }

        public TextureAtlasPosition this[string textureCode]
        {
            get
            {
                if (textureCode == "rot-solids" || textureCode == "rot-spill")
                {
                    return blockTextureSource[textureCode];
                }

                if (!string.IsNullOrWhiteSpace(CurrentTextureCode)
                    && textureCode == CurrentTextureCode)
                {
                    if (currentTexturePosition != null)
                    {
                        return currentTexturePosition;
                    }

                    if (string.IsNullOrWhiteSpace(CurrentTextureName))
                    {
                        return blockTextureSource["transparent"];
                    }

                    return blockTextureSource[CurrentTextureName];
                }

                if (textureCode == "ceramic" || textureCode == "mat")
                {
                    return blockTextureSource["ceramic"];
                }

                return blockTextureSource["transparent"];
            }
        }

        public Size2i AtlasSize => capi.BlockTextureAtlas.Size;

        public void SetCurrentMapping(string textureCode, string textureName)
        {
            CurrentTextureCode = textureCode;
            CurrentTextureName = textureName;
            currentTexturePosition = null;
        }

        public void SetCurrentTexture(string textureCode, TextureAtlasPosition texturePosition)
        {
            CurrentTextureCode = textureCode;
            CurrentTextureName = null;
            currentTexturePosition = texturePosition;
        }
    }
}
