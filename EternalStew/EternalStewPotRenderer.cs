using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace EternalStew
{
    /// <summary>
    /// Client-side lid renderer + simmer loop for the perpetual stew pot, mirroring vanilla pot behaviour.
    /// </summary>
    public class EternalStewPotRenderer : IRenderer, IDisposable
    {
        private readonly ICoreClientAPI capi;
        private readonly BlockEntityEternalStewPot be;
        private readonly Matrixf modelMat = new Matrixf();

        private MultiTextureMeshRef lidRef;
        private ILoadedSound simmerSound;

        public double RenderOrder => 0.5;
        public int RenderRange => 24;

        public EternalStewPotRenderer(ICoreClientAPI capi, BlockEntityEternalStewPot be)
        {
            this.capi = capi;
            this.be = be;
            RebuildLidMesh();
        }

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            if (capi == null || be?.Block == null)
            {
                UpdateSound(0f, false);
                return;
            }

            if (lidRef == null)
            {
                RebuildLidMesh();
                if (lidRef == null)
                {
                    UpdateSound(0f, false);
                    return;
                }
            }

            bool showLid = be.ShouldShowLid();
            float intensity = CalcIntensity(showLid);
            UpdateSound(intensity, showLid && intensity > 0f);

            if (!showLid)
            {
                return;
            }

            if (capi.World?.Player?.Entity == null)
            {
                return;
            }
            IRenderAPI rpi = capi.Render;
            Vec3d camPos = capi.World.Player.Entity.CameraPos;

            rpi.GlDisableCullFace();
            rpi.GlToggleBlend(true, 0);

            IStandardShaderProgram prog = rpi.PreparedStandardShader(be.Pos.X, be.Pos.Y, be.Pos.Z);
            prog.DontWarpVertices = 0;
            prog.AddRenderFlags = 0;
            prog.RgbaAmbientIn = rpi.AmbientColor;
            prog.RgbaFogIn = rpi.FogColor;
            prog.FogMinIn = rpi.FogMin;
            prog.FogDensityIn = rpi.FogDensity;
            prog.RgbaTint = ColorUtil.WhiteArgbVec;
            prog.NormalShaded = 1;
            prog.ExtraGodray = 0f;
            prog.SsaoAttn = 0f;
            prog.AlphaTest = 0.05f;
            prog.OverlayOpacity = 0f;

            float jiggle = ComputeJiggle(intensity);
            prog.ModelMatrix = modelMat.Identity()
                .Translate(be.Pos.X - camPos.X, be.Pos.Y - camPos.Y, be.Pos.Z - camPos.Z)
                .Translate(0f, jiggle, 0f)
                .Values;
            prog.ViewMatrix = rpi.CameraMatrixOriginf;
            prog.ProjectionMatrix = rpi.CurrentProjectionMatrix;

            rpi.RenderMultiTextureMesh(lidRef, "tex", 0);
            prog.Stop();
        }

        public void Dispose()
        {
            DisposeMesh();
            if (simmerSound != null)
            {
                simmerSound.Stop();
                simmerSound.Dispose();
                simmerSound = null;
            }
        }

        private void RebuildLidMesh()
        {
            DisposeMesh();
            MeshData lid = be?.GetLidMesh();
            if (lid == null) return;
            lidRef = capi.Render.UploadMultiTextureMesh(lid);
        }

        private void DisposeMesh()
        {
            if (lidRef == null) return;
            lidRef.Dispose();
            lidRef = null;
        }

        private float CalcIntensity(bool showLid)
        {
            EsStewData stew = be?.Stew;
            if (stew == null || !showLid) return 0f;

            bool simmering = stew.State == EsStewState.Simmering || stew.State == EsStewState.Raw;
            if (!simmering) return 0f;

            float temp = stew.CurrentTempF;
            float intensity = GameMath.Clamp((temp - BlockEternalStewPot.SimmerTempC + 5f) / 35f, 0f, 1f);
            return intensity;
        }

        private float ComputeJiggle(float intensity)
        {
            if (intensity <= 0f) return 0f;
            float amp = 0.0035f + 0.0065f * intensity;
            float speed = 6f + 6f * intensity;
            return GameMath.Sin((float)capi.InWorldEllapsedMilliseconds / 1000f * speed) * amp;
        }

        private void UpdateSound(float intensity, bool shouldPlay)
        {
            if (!shouldPlay)
            {
                if (simmerSound != null)
                {
                    simmerSound.Stop();
                    simmerSound.Dispose();
                    simmerSound = null;
                }
                return;
            }

            float volume = GameMath.Clamp(0.5f + intensity, 0f, 1.2f);
            if (volume <= 0f)
            {
                if (simmerSound != null)
                {
                    simmerSound.Stop();
                    simmerSound.Dispose();
                    simmerSound = null;
                }
                return;
            }

            if (capi?.World == null || be == null)
            {
                return;
            }

            if (simmerSound == null)
            {
                var loaded = capi.World.LoadSound(new SoundParams
                {
                    Location = new AssetLocation("game:sounds/effect/cooking"),
                    ShouldLoop = true,
                    Position = be.Pos.ToVec3f().Add(0.5f, 0.25f, 0.5f),
                    DisposeOnFinish = false,
                    Range = 8f,
                    ReferenceDistance = 2f,
                    Volume = volume
                });
                if (loaded == null)
                {
                    capi?.World?.Logger?.Notification("[EternalStew] simmer sound failed to load");
                    return;
                }
                simmerSound = loaded;
                simmerSound.Start();
            }

            if (simmerSound != null)
            {
                simmerSound.SetVolume(volume);
                simmerSound.SetPosition(be.Pos.ToVec3f().Add(0.5f, 0.25f, 0.5f));
            }
        }
    }
}
