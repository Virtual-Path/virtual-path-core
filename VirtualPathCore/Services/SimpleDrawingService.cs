using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StbImageSharp;
using VirtualPathCore.Contracts.Services;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Graphics.OpenGL;
using VirtualPathCore.Helpers;
using Silk.NET.Maths;
using Silk.NET.OpenGLES;
using Shader = VirtualPathCore.Graphics.OpenGL.Shader;
using Camera = VirtualPathCore.Graphics.Core.Camera;
using VirtualPathCore.ViewModels;
using Texture = VirtualPathCore.Graphics.OpenGL.Texture;

namespace VirtualPathCore.Services
{
    public class SimpleDrawingService : IDrawingService
    {
        /// <summary>
        /// 图形宿主。抽象成接口而非具体 <see cref="Renderer"/>，使同一套绘制逻辑
        /// 既能跑在 Avalonia 视口里，也能跑在无 UI 进程的离屏宿主里（虚拟相机）。
        /// </summary>
        private IGraphicsHost<GL> renderer = null!;
        private IRenderSurface surface = null!;

        /// <summary>成像表面尺寸。视口宿主取控件尺寸，离屏宿主取 FBO 尺寸。</summary>
        private int SurfaceWidth => surface.RenderTargetWidth;

        /// <inheritdoc cref="SurfaceWidth"/>
        private int SurfaceHeight => surface.RenderTargetHeight;

        /// <summary>请求重绘。无 UI 宿主据此决定是否渲染下一帧。</summary>
        private void RequestRender() => surface.RequestRender();
        private SceneService sceneService = null!;
        private Camera camera = null!;
        private OrbitCameraController orbitController = null!;

        private RenderPipeline pbrPipeline = null!;
        private RenderPipeline? gridPipeline;
        private RenderPipeline? gizmoPipeline;
        private RenderPipeline? shadowPipeline;
        private Mesh? gridMesh;

        private int _shadowMapSize;
        private uint _shadowFbo;
        private uint _shadowTexture;
        private uint _shadowDepthRbo;
        private bool _shadowMapReady;
        private bool _shadowsAvailable;
        private Matrix4X4<float> _lightViewProj = Matrix4X4<float>.Identity;
        private float _shadowStrength = 0.88f;
        private static readonly Vector3D<float> FallbackLightDirection = Vector3D.Normalize(new Vector3D<float>(0.55f, -0.68f, 0.48f));
        private readonly Dictionary<string, int> _attribCache = new();
        private readonly Dictionary<string, int> _gridAttribCache = new();
        private readonly Dictionary<string, int> _gizmoAttribCache = new();

        private bool _isInitialized;
        private int _frameDrawCalls;
        // Set on the UI thread from SceneService events, cleared on the render thread after rebuilding batches.
        private volatile bool _batchesDirty = true;
        private MeshBatchPlan? _batchPlan;
        private readonly List<Mesh> _batchMeshes = new();
        // Render-thread only: GPU mesh handles uploaded from MeshBlueprint (see Render()).
        private readonly Dictionary<SceneObject, (MeshData Blueprint, Mesh Gpu)> _uploadedMeshes = new();
        private Mesh? _measureMesh;
        private volatile bool _measurementsDirty = true;

        /// <summary>Number of mesh / overlay draw calls issued during the last rendered frame (all viewports).</summary>
        public int LastFrameDrawCalls { get; private set; }

        private bool _isMouseDown;
        private float _lastMouseX, _lastMouseY;
        private bool _gizmoInitialized;
        private Mesh? _gizmoMeshTranslateX;
        private Mesh? _gizmoMeshTranslateY;
        private Mesh? _gizmoMeshTranslateZ;
        private Mesh? _gizmoMeshRotateX;
        private Mesh? _gizmoMeshRotateY;
        private Mesh? _gizmoMeshRotateZ;
        private Mesh? _gizmoMeshScaleX;
        private Mesh? _gizmoMeshScaleY;
        private Mesh? _gizmoMeshScaleZ;
        private Mesh? _gizmoMeshPlaneXY;
        private Mesh? _gizmoMeshPlaneXZ;
        private Mesh? _gizmoMeshPlaneYZ;

        private readonly Dictionary<string, Texture> _textureCache = new(StringComparer.OrdinalIgnoreCase);

        // Viewport cameras
    private Camera _camTop = null!;
    private Camera _camFront = null!;
    private Camera _camRight = null!;

    // Axis indicator
    private Camera _axisCamera = null!;
    private Mesh? _axisMesh;

        public void Load(object[] args)
        {
            if (args == null || args.Length < 2)
                throw new ArgumentException("Expected args: IGraphicsHost<GL>, SceneService");

            // 接受任意 IGraphicsHost<GL> 实现：Avalonia 的 Renderer，或无 UI 的离屏宿主
            renderer = args[0] as IGraphicsHost<GL>
                ?? throw new ArgumentException("First arg must implement IGraphicsHost<GL>");
            sceneService = args[1] as SceneService ?? throw new ArgumentException("Second arg must be SceneService");
            sceneService.SetHost(renderer);

            // 表面尺寸与重绘请求是宿主职责（IRenderSurface），绘图服务不关心宿主是窗口还是离屏。
            // 两个接口合一传入的宿主（Avalonia Renderer）直接满足；分离时也可显式提供。
            surface = args.Length > 2 && args[2] is IRenderSurface explicitSurface
                ? explicitSurface
                : renderer as IRenderSurface
                  ?? throw new ArgumentException(
                      "Graphics host must also implement IRenderSurface (surface size + RequestRender)");

            camera = new Camera
            {
                Position = new Vector3D<float>(0.0f, 2.0f, 8.0f),
                Fov = 45.0f
            };
            _camTop = new Camera
            {
                Position = new Vector3D<float>(0, 10, 0),
                Fov = 45.0f,
                ProjectionType = ProjectionType.Orthographic,
                OrthoSize = 5.0f
            };
            _camTop.SetRotation(-90, 0);
            _camFront = new Camera
            {
                Position = new Vector3D<float>(0, 0, 10),
                Fov = 45.0f,
                ProjectionType = ProjectionType.Orthographic,
                OrthoSize = 5.0f
            };
            _camFront.SetRotation(0, -90);
            _camRight = new Camera
            {
                Position = new Vector3D<float>(10, 0, 0),
                Fov = 45.0f,
                ProjectionType = ProjectionType.Orthographic,
                OrthoSize = 5.0f
            };
            _camRight.SetRotation(0, -180);

            _axisCamera = new Camera { Fov = 45.0f, OrthoSize = 2.0f, Near = 0.01f, Far = 100.0f };

            orbitController = new OrbitCameraController(camera) { Distance = 8.0f };
            sceneService.Scene.MainCamera = camera;

            sceneService.Scene.PropertyChanged += OnScenePropertyChanged;
            sceneService.SceneChanged += OnSceneChangedForBatches;
            sceneService.RenderStateChanged += OnSceneChangedForBatches;
            sceneService.Measurements.Changed += OnMeasurementsChanged;
            _batchesDirty = true;
            _measurementsDirty = true;

            string shaderPath = Path.Combine(AppContext.BaseDirectory, "Resources", "Shaders");
            try
            {
                using Shader vs = new(renderer, ShaderType.VertexShader, File.ReadAllText(Path.Combine(shaderPath, "PBR.vert")));
                using Shader fs = new(renderer, ShaderType.FragmentShader, File.ReadAllText(Path.Combine(shaderPath, "PBR.frag")));
                pbrPipeline = new RenderPipeline(renderer, vs, fs);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to load PBR shaders", ex);
            }

            try
            {
                string sVertPath = Path.Combine(shaderPath, "Shadow.vert");
                string sFragPath = Path.Combine(shaderPath, "Shadow.frag");
                if (File.Exists(sVertPath) && File.Exists(sFragPath))
                {
                    using Shader svs = new(renderer, ShaderType.VertexShader, File.ReadAllText(sVertPath));
                    using Shader sfs = new(renderer, ShaderType.FragmentShader, File.ReadAllText(sFragPath));
                    shadowPipeline = new RenderPipeline(renderer, svs, sfs);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SimpleDrawingService] Failed to set up shadow pass: {ex.Message}");
                shadowPipeline = null;
            }

            try
            {
                string gridVertPath = Path.Combine(shaderPath, "Grid.vert");
                string gridFragPath = Path.Combine(shaderPath, "Grid.frag");
                if (File.Exists(gridVertPath) && File.Exists(gridFragPath))
                {
                    using Shader gvs = new(renderer, ShaderType.VertexShader, File.ReadAllText(gridVertPath));
                    using Shader gfs = new(renderer, ShaderType.FragmentShader, File.ReadAllText(gridFragPath));
                    gridPipeline = new RenderPipeline(renderer, gvs, gfs);
                    _gridAttribCache["In_Position"] = gridPipeline.GetAttribLocation("In_Position");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SimpleDrawingService] Failed to load grid shaders: {ex.Message}");
            }

            try
            {
                string gVertPath = Path.Combine(shaderPath, "Gizmo.vert");
                string gFragPath = Path.Combine(shaderPath, "Gizmo.frag");
                if (File.Exists(gVertPath) && File.Exists(gFragPath))
                {
                    using Shader gvs = new(renderer, ShaderType.VertexShader, File.ReadAllText(gVertPath));
                    using Shader gfs = new(renderer, ShaderType.FragmentShader, File.ReadAllText(gFragPath));
                    gizmoPipeline = new RenderPipeline(renderer, gvs, gfs);
                    _gizmoAttribCache["In_Position"] = gizmoPipeline.GetAttribLocation("In_Position");
                    _gizmoAttribCache["In_Color"] = gizmoPipeline.GetAttribLocation("In_Color");
                    _gizmoInitialized = true;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SimpleDrawingService] Failed to load gizmo shaders: {ex.Message}");
            }

            CacheAttribLocations();
            BuildGridMesh();
            BuildGizmoMeshes();
            BuildSelectionBoxMesh();
            BuildAxisMesh();
            BuildOriginMarker();
            BuildSectionPlaneMesh();

            _isInitialized = true;
        }

        private unsafe void CreateShadowMap(int size)
        {
            if (shadowPipeline == null) return;
            GL gl = renderer.GetContext();
            _shadowMapSize = size;
            _shadowTexture = gl.GenTexture();
            gl.BindTexture(GLEnum.Texture2D, _shadowTexture);
            gl.TexImage2D(GLEnum.Texture2D, 0, (int)GLEnum.Rgba8, (uint)size, (uint)size, 0,
                GLEnum.Rgba, GLEnum.UnsignedByte, null);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Nearest);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Nearest);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.ClampToEdge);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.ClampToEdge);
            gl.BindTexture(GLEnum.Texture2D, 0);

            _shadowDepthRbo = gl.GenRenderbuffer();
            gl.BindRenderbuffer(GLEnum.Renderbuffer, _shadowDepthRbo);
            gl.RenderbufferStorage(GLEnum.Renderbuffer, GLEnum.DepthComponent24, (uint)size, (uint)size);
            gl.BindRenderbuffer(GLEnum.Renderbuffer, 0);

            _shadowFbo = gl.GenFramebuffer();
            gl.BindFramebuffer(GLEnum.Framebuffer, _shadowFbo);
            gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, _shadowTexture, 0);
            gl.FramebufferRenderbuffer(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Renderbuffer, _shadowDepthRbo);
            _shadowMapReady = gl.CheckFramebufferStatus(GLEnum.Framebuffer) == GLEnum.FramebufferComplete;
            gl.BindFramebuffer(GLEnum.Framebuffer, 0);

            if (!_shadowMapReady)
                DestroyShadowMap(gl);
        }

        private bool EnsureShadowMap(int size, GL gl)
        {
            if (shadowPipeline == null) return false;
            if (_shadowMapReady && _shadowMapSize == size) return true;
            DestroyShadowMap(gl);
            CreateShadowMap(size);
            return _shadowMapReady;
        }

        private void DestroyShadowMap(GL gl)
        {
            if (_shadowFbo != 0) { gl.DeleteFramebuffer(_shadowFbo); _shadowFbo = 0; }
            if (_shadowTexture != 0) { gl.DeleteTexture(_shadowTexture); _shadowTexture = 0; }
            if (_shadowDepthRbo != 0) { gl.DeleteRenderbuffer(_shadowDepthRbo); _shadowDepthRbo = 0; }
            _shadowMapReady = false;
            _shadowsAvailable = false;
            _shadowMapSize = 0;
        }

        private unsafe void RenderShadowMap(IReadOnlyList<SceneObject> sceneObjects, GL gl)
        {
            _shadowsAvailable = false;
            var quality = sceneService.RenderQuality;
            var directional = sceneService.Scene.Lighting.DirectionalLight;
            bool castShadows = directional is not { Enabled: true } || directional.CastShadows;
            if (!quality.ShadowsEnabled || quality.ShadowMapSize <= 0 || !castShadows || shadowPipeline == null || sceneObjects.Count == 0)
                return;

            var bounds = ShadowMapMath.ComputeBounds(sceneObjects);
            if (bounds == null)
                return;

            int shadowSize = Math.Clamp(quality.ShadowMapSize, 256, 4096);
            if (!EnsureShadowMap(shadowSize, gl))
                return;

            var lightDir = directional is { Enabled: true } ? directional.Direction : FallbackLightDirection;
            _shadowStrength = directional is { Enabled: true } ? Math.Clamp(directional.ShadowStrength, 0f, 1f) : 0.88f;
            _lightViewProj = ShadowMapMath.BuildLightViewProjection(bounds.Value, lightDir, out _);

            int previousFbo = 0;
            gl.GetInteger((GLEnum)0x8CA6, &previousFbo);

            gl.BindFramebuffer(GLEnum.Framebuffer, _shadowFbo);
            gl.Viewport(0, 0, (uint)_shadowMapSize, (uint)_shadowMapSize);
            gl.Disable(GLEnum.ScissorTest);
            gl.Disable(GLEnum.Blend);
            gl.Enable(GLEnum.DepthTest);
            gl.DepthMask(true);
            gl.ColorMask(true, true, true, true);
            gl.Disable(GLEnum.CullFace);
            // White clears to a packed depth >= 1.0, which the shader treats as fully lit.
            gl.ClearColor(1f, 1f, 1f, 1f);
            gl.Clear((uint)(GLEnum.ColorBufferBit | GLEnum.DepthBufferBit));

            shadowPipeline.Bind();
            if (_batchPlan != null && _batchPlan.Batches.Count > 0)
            {
                shadowPipeline.SetUniform("ObjectToClip", _lightViewProj);
                int batchCount = Math.Min(_batchPlan.Batches.Count, _batchMeshes.Count);
                for (int i = 0; i < batchCount; i++)
                {
                    _batchMeshes[i].Draw();
                    _frameDrawCalls++;
                }
            }
            foreach (var obj in _batchPlan?.Unbatched ?? sceneObjects)
            {
                if (!obj.Active || obj.Mesh == null) continue;
                shadowPipeline.SetUniform("ObjectToClip", obj.Transform.WorldMatrix * _lightViewProj);
                obj.Mesh.Draw();
                _frameDrawCalls++;
            }
            shadowPipeline.Unbind();

            gl.BindFramebuffer(GLEnum.Framebuffer, (uint)previousFbo);
            _shadowsAvailable = true;
        }

        private Mesh? _originMarkerMesh;
        private Mesh? _selectionBoxMesh;
        private Mesh? _sectionPlaneMesh;
        private Mesh? _dimensionMeshX;
        private Mesh? _dimensionMeshY;
        private Mesh? _dimensionMeshZ;
        private Bounds3? _dimensionBounds;

        /// <summary>Unit square grid in the XZ plane, oriented and scaled per frame for the section plane.</summary>
        private void BuildSectionPlaneMesh()
        {
            if (!_gizmoInitialized || gizmoPipeline == null) return;
            var vertices = new List<Vertex>();
            var indices = new List<uint>();
            var white = new Vector4D<float>(1f, 1f, 1f, 1f);
            void AddLine(Vector3D<float> a, Vector3D<float> b)
            {
                uint i0 = (uint)vertices.Count;
                vertices.Add(new Vertex(a, color: white));
                vertices.Add(new Vertex(b, color: white));
                indices.Add(i0);
                indices.Add(i0 + 1);
            }
            foreach (float t in new[] { -1f, -0.5f, 0f, 0.5f, 1f })
            {
                AddLine(new Vector3D<float>(t, 0f, -1f), new Vector3D<float>(t, 0f, 1f));
                AddLine(new Vector3D<float>(-1f, 0f, t), new Vector3D<float>(1f, 0f, t));
            }
            _sectionPlaneMesh = CreateSimpleMesh(vertices.ToArray(), indices.ToArray(), _gizmoAttribCache);
        }

        private void EnsureDimensionMeshes(Bounds3 bounds)
        {
            if (_dimensionBounds.HasValue && _dimensionBounds.Value == bounds && _dimensionMeshX != null)
                return;
            _dimensionMeshX?.Dispose();
            _dimensionMeshY?.Dispose();
            _dimensionMeshZ?.Dispose();
            var lines = DimensionGeometry.ForBounds(bounds);
            Mesh Build(DimensionLine line)
            {
                var vertices = new List<Vertex>();
                var indices = new List<uint>();
                var white = new Vector4D<float>(1f, 1f, 1f, 1f);
                void AddSegment(Vector3D<float> a, Vector3D<float> b)
                {
                    uint i0 = (uint)vertices.Count;
                    vertices.Add(new Vertex(a, color: white));
                    vertices.Add(new Vertex(b, color: white));
                    indices.Add(i0);
                    indices.Add(i0 + 1);
                }
                AddSegment(line.A, line.B);
                AddSegment(line.A - line.TickDirection, line.A + line.TickDirection);
                AddSegment(line.B - line.TickDirection, line.B + line.TickDirection);
                return CreateSimpleMesh(vertices.ToArray(), indices.ToArray(), _gizmoAttribCache);
            }
            _dimensionMeshX = Build(lines[0]);
            _dimensionMeshY = Build(lines[1]);
            _dimensionMeshZ = Build(lines[2]);
            _dimensionBounds = bounds;
        }

        private void DrawSectionPlane(Camera cam, GL gl)
        {
            var state = sceneService.SectionPlane;
            if (!state.Enabled || _sectionPlaneMesh == null || gizmoPipeline == null)
                return;
            var orientation = state.Axis switch
            {
                0 => Matrix4X4.CreateRotationZ(-MathF.PI / 2f),
                2 => Matrix4X4.CreateRotationX(MathF.PI / 2f),
                _ => Matrix4X4<float>.Identity
            };
            var model = Matrix4X4.CreateScale(3f, 1f, 3f) * orientation * Matrix4X4.CreateTranslation(state.Origin);
            gl.Disable(GLEnum.DepthTest);
            gizmoPipeline.Bind();
            gizmoPipeline.SetUniform("View", cam.View);
            gizmoPipeline.SetUniform("Projection", cam.Projection);
            gizmoPipeline.SetUniform("Model", model);
            gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(1f, 0.62f, 0.15f, 1f));
            _sectionPlaneMesh.Draw(GLEnum.Lines);
            _frameDrawCalls++;
            gizmoPipeline.Unbind();
            gl.Enable(GLEnum.DepthTest);
        }

        private void DrawDimensionOverlay(Camera cam, Bounds3 bounds, GL gl)
        {
            if (!_gizmoInitialized || gizmoPipeline == null)
                return;
            EnsureDimensionMeshes(bounds);
            gl.Disable(GLEnum.DepthTest);
            gizmoPipeline.Bind();
            gizmoPipeline.SetUniform("View", cam.View);
            gizmoPipeline.SetUniform("Projection", cam.Projection);
            gizmoPipeline.SetUniform("Model", Matrix4X4<float>.Identity);
            DrawMesh(_dimensionMeshX, new Vector4D<float>(1f, 0.36f, 0.32f, 1f));
            DrawMesh(_dimensionMeshY, new Vector4D<float>(0.35f, 0.85f, 0.45f, 1f));
            DrawMesh(_dimensionMeshZ, new Vector4D<float>(0.32f, 0.78f, 1f, 1f));
            gizmoPipeline.Unbind();
            gl.Enable(GLEnum.DepthTest);

            void DrawMesh(Mesh? mesh, Vector4D<float> color)
            {
                if (mesh == null) return;
                gizmoPipeline.SetUniform("GizmoColor", color);
                mesh.Draw(GLEnum.Lines);
                _frameDrawCalls++;
            }
        }

        /// <summary>Main perspective camera used for viewport picking and gizmo interaction.</summary>
        public Camera Camera => camera;

        private void BuildSelectionBoxMesh()
        {
            if (gizmoPipeline == null) return;
            var vertices = new List<Vertex>();
            for (int i = 0; i < 8; i++)
            {
                float x = (i & 1) == 0 ? -0.5f : 0.5f;
                float y = (i & 2) == 0 ? -0.5f : 0.5f;
                float z = (i & 4) == 0 ? -0.5f : 0.5f;
                vertices.Add(new Vertex(new Vector3D<float>(x, y, z), color: new Vector4D<float>(1, 1, 1, 1)));
            }
            uint[] edges = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7 };
            _selectionBoxMesh = CreateSimpleMesh(vertices.ToArray(), edges, _gizmoAttribCache);
        }

        private void DrawSelectionOutline(Camera cam, SceneObjectViewModel? vm, Vector4D<float> color, GL gl)
        {
            if (vm == null || !_gizmoInitialized || gizmoPipeline == null || _selectionBoxMesh == null) return;
            if (!PickingService.TryGetWorldBounds(vm, out var min, out var max)) return;
            _frameDrawCalls++;
            var center = new Vector3D<float>((min.X + max.X) * 0.5f, (min.Y + max.Y) * 0.5f, (min.Z + max.Z) * 0.5f);
            var size = new Vector3D<float>(MathF.Max(max.X - min.X, 0.001f), MathF.Max(max.Y - min.Y, 0.001f), MathF.Max(max.Z - min.Z, 0.001f));
            gl.Disable(GLEnum.DepthTest);
            gizmoPipeline.Bind();
            gizmoPipeline.SetUniform("View", cam.View);
            gizmoPipeline.SetUniform("Projection", cam.Projection);
            gizmoPipeline.SetUniform("GizmoColor", color);
            var model = Matrix4X4.CreateScale(size) * Matrix4X4.CreateTranslation(center);
            gizmoPipeline.SetUniform("Model", model);
            _selectionBoxMesh.Draw(GLEnum.Lines);
            gizmoPipeline.Unbind();
            gl.Enable(GLEnum.DepthTest);
        }

        private void BuildOriginMarker()
        {
            var cube = SceneObjectViewModel.CreateCube("OriginMarker");
            if (cube.SceneObject.MeshBlueprint != null)
            {
                _originMarkerMesh = new Mesh(renderer, cube.SceneObject.MeshBlueprint.Vertices, cube.SceneObject.MeshBlueprint.Indices);
                _originMarkerMesh.SetupAttributes(
                    _attribCache["In_Position"], _attribCache["In_Normal"],
                    _attribCache["In_Tangent"], _attribCache["In_Bitangent"],
                    _attribCache["In_Color"], _attribCache["In_TexCoord"]);
            }
        }

        private void CacheAttribLocations()
        {
            _attribCache["In_Position"] = pbrPipeline.GetAttribLocation("In_Position");
            _attribCache["In_Normal"] = pbrPipeline.GetAttribLocation("In_Normal");
            _attribCache["In_Tangent"] = pbrPipeline.GetAttribLocation("In_Tangent");
            _attribCache["In_Bitangent"] = pbrPipeline.GetAttribLocation("In_Bitangent");
            _attribCache["In_Color"] = pbrPipeline.GetAttribLocation("In_Color");
            _attribCache["In_TexCoord"] = pbrPipeline.GetAttribLocation("In_TexCoord");
        }

        private Mesh CreateSimpleMesh(Vertex[] vertices, uint[] indices, Dictionary<string, int> attribCache)
        {
            var mesh = new Mesh(renderer, vertices, indices);
            mesh.SetupAttributes(
                attribCache.GetValueOrDefault("In_Position", -1),
                -1, -1, -1,
                attribCache.GetValueOrDefault("In_Color", -1),
                -1);
            return mesh;
        }

        private void BuildGridMesh()
        {
            if (gridPipeline == null) return;
            var scene = sceneService.Scene;
            float size = scene.GridSize;
            int divs = scene.GridSubdivisions;
            float half = size / 2f;
            float step = size / divs;

            var verts = new List<Vertex>();
            var idx = new List<uint>();

            for (int i = 0; i <= divs; i++)
            {
                float t = -half + i * step;
                verts.Add(new Vertex(new Vector3D<float>(t, 0, -half)));
                verts.Add(new Vertex(new Vector3D<float>(t, 0, half)));
                verts.Add(new Vertex(new Vector3D<float>(-half, 0, t)));
                verts.Add(new Vertex(new Vector3D<float>(half, 0, t)));
            }

            for (uint j = 0; j < verts.Count; j++)
                idx.Add(j);

            gridMesh = CreateSimpleMesh(verts.ToArray(), idx.ToArray(), _gridAttribCache);
        }

        private void BuildGizmoMeshes()
        {
            if (!_gizmoInitialized) return;

            float len = 0.5f;
            float head = 0.1f;

            var vertsX = new List<Vertex>();
            var idxX = new List<uint>();
            vertsX.Add(new Vertex(Vector3D<float>.Zero, color: new Vector4D<float>(1, 0, 0, 1)));
            vertsX.Add(new Vertex(new Vector3D<float>(len - head, 0, 0), color: new Vector4D<float>(1, 0, 0, 1)));
            vertsX.Add(new Vertex(new Vector3D<float>(len, 0, 0), color: new Vector4D<float>(1, 0, 0, 1)));
            vertsX.Add(new Vertex(new Vector3D<float>(len - head * 2, -head * 0.5f, 0), color: new Vector4D<float>(1, 0, 0, 1)));
            vertsX.Add(new Vertex(new Vector3D<float>(len - head * 2, head * 0.5f, 0), color: new Vector4D<float>(1, 0, 0, 1)));
            for (uint j = 0; j < 5; j++) idxX.Add(j);

            var vertsY = new List<Vertex>();
            var idxY = new List<uint>();
            vertsY.Add(new Vertex(Vector3D<float>.Zero, color: new Vector4D<float>(0, 1, 0, 1)));
            vertsY.Add(new Vertex(new Vector3D<float>(0, len - head, 0), color: new Vector4D<float>(0, 1, 0, 1)));
            vertsY.Add(new Vertex(new Vector3D<float>(0, len, 0), color: new Vector4D<float>(0, 1, 0, 1)));
            vertsY.Add(new Vertex(new Vector3D<float>(-head * 0.5f, len - head * 2, 0), color: new Vector4D<float>(0, 1, 0, 1)));
            vertsY.Add(new Vertex(new Vector3D<float>(head * 0.5f, len - head * 2, 0), color: new Vector4D<float>(0, 1, 0, 1)));
            for (uint j = 0; j < 5; j++) idxY.Add(j);

            var vertsZ = new List<Vertex>();
            var idxZ = new List<uint>();
            vertsZ.Add(new Vertex(Vector3D<float>.Zero, color: new Vector4D<float>(0, 0, 1, 1)));
            vertsZ.Add(new Vertex(new Vector3D<float>(0, 0, len - head), color: new Vector4D<float>(0, 0, 1, 1)));
            vertsZ.Add(new Vertex(new Vector3D<float>(0, 0, len), color: new Vector4D<float>(0, 0, 1, 1)));
            vertsZ.Add(new Vertex(new Vector3D<float>(0, -head * 0.5f, len - head * 2), color: new Vector4D<float>(0, 0, 1, 1)));
            vertsZ.Add(new Vertex(new Vector3D<float>(0, head * 0.5f, len - head * 2), color: new Vector4D<float>(0, 0, 1, 1)));
            for (uint j = 0; j < 5; j++) idxZ.Add(j);

            _gizmoMeshTranslateX = CreateSimpleMesh(vertsX.ToArray(), idxX.ToArray(), _gizmoAttribCache);
            _gizmoMeshTranslateY = CreateSimpleMesh(vertsY.ToArray(), idxY.ToArray(), _gizmoAttribCache);
            _gizmoMeshTranslateZ = CreateSimpleMesh(vertsZ.ToArray(), idxZ.ToArray(), _gizmoAttribCache);

            // Rotation gizmos (circles)
            float radius = 0.6f;
            int segments = 32;

            var vertsRotX = new List<Vertex>();
            var idxRotX = new List<uint>();
            for (int i = 0; i <= segments; i++)
            {
                float angle = i * 2 * MathF.PI / segments;
                float y = radius * MathF.Cos(angle);
                float z = radius * MathF.Sin(angle);
                vertsRotX.Add(new Vertex(new Vector3D<float>(0, y, z), color: new Vector4D<float>(1, 0, 0, 1)));
            }
            for (uint j = 0; j < (uint)vertsRotX.Count; j++) idxRotX.Add(j);

            var vertsRotY = new List<Vertex>();
            var idxRotY = new List<uint>();
            for (int i = 0; i <= segments; i++)
            {
                float angle = i * 2 * MathF.PI / segments;
                float x = radius * MathF.Cos(angle);
                float z = radius * MathF.Sin(angle);
                vertsRotY.Add(new Vertex(new Vector3D<float>(x, 0, z), color: new Vector4D<float>(0, 1, 0, 1)));
            }
            for (uint j = 0; j < (uint)vertsRotY.Count; j++) idxRotY.Add(j);

            var vertsRotZ = new List<Vertex>();
            var idxRotZ = new List<uint>();
            for (int i = 0; i <= segments; i++)
            {
                float angle = i * 2 * MathF.PI / segments;
                float x = radius * MathF.Cos(angle);
                float y = radius * MathF.Sin(angle);
                vertsRotZ.Add(new Vertex(new Vector3D<float>(x, y, 0), color: new Vector4D<float>(0, 0, 1, 1)));
            }
            for (uint j = 0; j < (uint)vertsRotZ.Count; j++) idxRotZ.Add(j);

            _gizmoMeshRotateX = CreateSimpleMesh(vertsRotX.ToArray(), idxRotX.ToArray(), _gizmoAttribCache);
            _gizmoMeshRotateY = CreateSimpleMesh(vertsRotY.ToArray(), idxRotY.ToArray(), _gizmoAttribCache);
            _gizmoMeshRotateZ = CreateSimpleMesh(vertsRotZ.ToArray(), idxRotZ.ToArray(), _gizmoAttribCache);

            // Scale gizmos (lines with cubes at ends)
            float scaleLen = 0.5f;
            float cubeSize = 0.05f;

            var vertsScaleX = new List<Vertex>();
            var idxScaleX = new List<uint>();
            vertsScaleX.Add(new Vertex(Vector3D<float>.Zero, color: new Vector4D<float>(1, 0, 0, 1)));
            vertsScaleX.Add(new Vertex(new Vector3D<float>(scaleLen, 0, 0), color: new Vector4D<float>(1, 0, 0, 1)));
            vertsScaleX.Add(new Vertex(new Vector3D<float>(scaleLen - cubeSize, -cubeSize, -cubeSize), color: new Vector4D<float>(1, 0, 0, 1)));
            vertsScaleX.Add(new Vertex(new Vector3D<float>(scaleLen, cubeSize, -cubeSize), color: new Vector4D<float>(1, 0, 0, 1)));
            vertsScaleX.Add(new Vertex(new Vector3D<float>(scaleLen, cubeSize, cubeSize), color: new Vector4D<float>(1, 0, 0, 1)));
            vertsScaleX.Add(new Vertex(new Vector3D<float>(scaleLen - cubeSize, -cubeSize, cubeSize), color: new Vector4D<float>(1, 0, 0, 1)));
            vertsScaleX.Add(new Vertex(new Vector3D<float>(scaleLen, -cubeSize, -cubeSize), color: new Vector4D<float>(1, 0, 0, 1)));
            vertsScaleX.Add(new Vertex(new Vector3D<float>(scaleLen, -cubeSize, cubeSize), color: new Vector4D<float>(1, 0, 0, 1)));
            for (uint j = 0; j < (uint)vertsScaleX.Count; j++) idxScaleX.Add(j);

            var vertsScaleY = new List<Vertex>();
            var idxScaleY = new List<uint>();
            vertsScaleY.Add(new Vertex(Vector3D<float>.Zero, color: new Vector4D<float>(0, 1, 0, 1)));
            vertsScaleY.Add(new Vertex(new Vector3D<float>(0, scaleLen, 0), color: new Vector4D<float>(0, 1, 0, 1)));
            vertsScaleY.Add(new Vertex(new Vector3D<float>(-cubeSize, scaleLen - cubeSize, -cubeSize), color: new Vector4D<float>(0, 1, 0, 1)));
            vertsScaleY.Add(new Vertex(new Vector3D<float>(cubeSize, scaleLen, -cubeSize), color: new Vector4D<float>(0, 1, 0, 1)));
            vertsScaleY.Add(new Vertex(new Vector3D<float>(cubeSize, scaleLen, cubeSize), color: new Vector4D<float>(0, 1, 0, 1)));
            vertsScaleY.Add(new Vertex(new Vector3D<float>(-cubeSize, scaleLen - cubeSize, cubeSize), color: new Vector4D<float>(0, 1, 0, 1)));
            vertsScaleY.Add(new Vertex(new Vector3D<float>(-cubeSize, scaleLen, -cubeSize), color: new Vector4D<float>(0, 1, 0, 1)));
            vertsScaleY.Add(new Vertex(new Vector3D<float>(-cubeSize, scaleLen, cubeSize), color: new Vector4D<float>(0, 1, 0, 1)));
            for (uint j = 0; j < (uint)vertsScaleY.Count; j++) idxScaleY.Add(j);

            var vertsScaleZ = new List<Vertex>();
            var idxScaleZ = new List<uint>();
            vertsScaleZ.Add(new Vertex(Vector3D<float>.Zero, color: new Vector4D<float>(0, 0, 1, 1)));
            vertsScaleZ.Add(new Vertex(new Vector3D<float>(0, 0, scaleLen), color: new Vector4D<float>(0, 0, 1, 1)));
            vertsScaleZ.Add(new Vertex(new Vector3D<float>(-cubeSize, -cubeSize, scaleLen - cubeSize), color: new Vector4D<float>(0, 0, 1, 1)));
            vertsScaleZ.Add(new Vertex(new Vector3D<float>(cubeSize, -cubeSize, scaleLen), color: new Vector4D<float>(0, 0, 1, 1)));
            vertsScaleZ.Add(new Vertex(new Vector3D<float>(cubeSize, cubeSize, scaleLen), color: new Vector4D<float>(0, 0, 1, 1)));
            vertsScaleZ.Add(new Vertex(new Vector3D<float>(-cubeSize, cubeSize, scaleLen - cubeSize), color: new Vector4D<float>(0, 0, 1, 1)));
            vertsScaleZ.Add(new Vertex(new Vector3D<float>(-cubeSize, -cubeSize, scaleLen), color: new Vector4D<float>(0, 0, 1, 1)));
            vertsScaleZ.Add(new Vertex(new Vector3D<float>(-cubeSize, cubeSize, scaleLen), color: new Vector4D<float>(0, 0, 1, 1)));
            for (uint j = 0; j < (uint)vertsScaleZ.Count; j++) idxScaleZ.Add(j);

            _gizmoMeshScaleX = CreateSimpleMesh(vertsScaleX.ToArray(), idxScaleX.ToArray(), _gizmoAttribCache);
            _gizmoMeshScaleY = CreateSimpleMesh(vertsScaleY.ToArray(), idxScaleY.ToArray(), _gizmoAttribCache);
            _gizmoMeshScaleZ = CreateSimpleMesh(vertsScaleZ.ToArray(), idxScaleZ.ToArray(), _gizmoAttribCache);

            // Plane handles for translate mode. White vertices so the GizmoColor
            // uniform alone decides the colour: XY → Z blue, XZ → Y green, YZ → X red.
            float p0 = GizmoMath.PlaneInner, p1 = GizmoMath.PlaneOuter;
            var white = new Vector4D<float>(1, 1, 1, 1);
            _gizmoMeshPlaneXY = CreateSimpleMesh(new[]
            {
                new Vertex(new Vector3D<float>(p0, p0, 0), color: white),
                new Vertex(new Vector3D<float>(p1, p0, 0), color: white),
                new Vertex(new Vector3D<float>(p1, p1, 0), color: white),
                new Vertex(new Vector3D<float>(p0, p1, 0), color: white),
            }, new uint[] { 0, 1, 2, 3 }, _gizmoAttribCache);
            _gizmoMeshPlaneXZ = CreateSimpleMesh(new[]
            {
                new Vertex(new Vector3D<float>(p0, 0, p0), color: white),
                new Vertex(new Vector3D<float>(p1, 0, p0), color: white),
                new Vertex(new Vector3D<float>(p1, 0, p1), color: white),
                new Vertex(new Vector3D<float>(p0, 0, p1), color: white),
            }, new uint[] { 0, 1, 2, 3 }, _gizmoAttribCache);
            _gizmoMeshPlaneYZ = CreateSimpleMesh(new[]
            {
                new Vertex(new Vector3D<float>(0, p0, p0), color: white),
                new Vertex(new Vector3D<float>(0, p1, p0), color: white),
                new Vertex(new Vector3D<float>(0, p1, p1), color: white),
                new Vertex(new Vector3D<float>(0, p0, p1), color: white),
            }, new uint[] { 0, 1, 2, 3 }, _gizmoAttribCache);
        }

        private void BuildAxisMesh()
        {
            if (!_gizmoInitialized) return;

            float len = 0.8f;
            var verts = new List<Vertex>();
            var idx = new List<uint>();

            verts.Add(new Vertex(Vector3D<float>.Zero, color: new Vector4D<float>(1, 1, 1, 1)));
            verts.Add(new Vertex(new Vector3D<float>(len, 0, 0), color: new Vector4D<float>(1, 1, 1, 1)));
            verts.Add(new Vertex(Vector3D<float>.Zero, color: new Vector4D<float>(1, 1, 1, 1)));
            verts.Add(new Vertex(new Vector3D<float>(0, len, 0), color: new Vector4D<float>(1, 1, 1, 1)));
            verts.Add(new Vertex(Vector3D<float>.Zero, color: new Vector4D<float>(1, 1, 1, 1)));
            verts.Add(new Vertex(new Vector3D<float>(0, 0, len), color: new Vector4D<float>(1, 1, 1, 1)));

            for (uint j = 0; j < (uint)verts.Count; j++)
                idx.Add(j);

            _axisMesh = CreateSimpleMesh(verts.ToArray(), idx.ToArray(), _gizmoAttribCache);
        }

        private int ActiveExtraCount()
        {
            var s = sceneService.Scene;
            return (s.ShowTopView ? 1 : 0) + (s.ShowFrontView ? 1 : 0) + (s.ShowRightView ? 1 : 0);
        }

        private int TotalViewCount() => 1 + ActiveExtraCount();

        /// <summary>
        /// 设置主相机的观察目标与环绕参数。
        ///
        /// 编辑器里用户用鼠标拖拽改变视角，走的是 <see cref="Orbit"/> / <see cref="Pan"/> / <see cref="Zoom"/>；
        /// 而无 UI 的宿主（如离屏"虚拟相机"）没有鼠标，需要能直接指定机位。
        ///
        /// 角度约定：<paramref name="yawDegrees"/> / <paramref name="pitchDegrees"/> 描述的是
        /// <b>视线方向</b>（即 <see cref="Camera.Yaw"/> / <see cref="Camera.Pitch"/> 的定义），
        /// 因此直接写入相机即可被每帧的 <c>orbitController.Update()</c> 正确消费 ——
        /// 不要在这里调用 <c>Camera.LookAt</c>，那会再次改写 Yaw 并与控制器互相覆盖。
        /// </summary>
        /// <param name="target">观察目标点（轨道中心）。</param>
        /// <param name="distance">相机到目标点的距离。</param>
        /// <param name="pitchDegrees">视线俯仰角（度），正值抬头、负值俯视。</param>
        /// <param name="yawDegrees">
        /// 视线方位角（度），从 +X 轴起算：0° 表示看向 +X，90° 表示看向 +Z。
        /// 相机位于视线的反方向上。
        /// </param>
        public void SetCameraPose(Vector3D<float> target, float distance, float pitchDegrees, float yawDegrees)
        {
            if (camera == null)
                return;

            orbitController!.Target = target;
            orbitController.Distance = distance;

            camera.Pitch = pitchDegrees;
            camera.Yaw = yawDegrees;

            // 立即应用一次，避免要等下一帧 Update 才生效
            orbitController.Update(0.0);
            RequestRender();
        }

        /// <summary>设置主相机的垂直视场角（度）。</summary>
        public void SetCameraFov(float fovDegrees)
        {
            if (camera == null)
                return;

            camera.Fov = fovDegrees;
            RequestRender();
        }

        /// <summary>Place the orbit target on an object and move the camera to a useful distance.</summary>
        public void FrameOn(Vector3D<float> target)
        {
            if (camera == null)
                return;

            orbitController!.Target = target;
            orbitController.Distance = 6.0f;
            orbitController.Update(0.0);
            RequestRender();
        }

        /// <summary>Restore the default orbit target, distance and camera angles.</summary>
        public void ResetView()
        {
            if (camera == null)
                return;

            orbitController!.Target = Vector3D<float>.Zero;
            orbitController.Distance = 8.0f;
            camera.Pitch = 0f;
            camera.Yaw = -90f;
            orbitController.Update(0.0);
            RequestRender();
        }

        /// <summary>当前主相机位置（供宿主读取或做投影计算）。</summary>
        public Vector3D<float> CameraPosition => camera?.Position ?? Vector3D<float>.Zero;

        public float CameraFovDegrees => camera?.Fov ?? 45f;
        public float CameraNear => camera?.Near ?? 0.1f;
        public float CameraFar => camera?.Far ?? 1000f;
        public Vector3D<float> CameraFront => camera?.Front ?? -Vector3D<float>.UnitZ;
        public Vector3D<float> CameraUp => camera?.Up ?? Vector3D<float>.UnitY;
        public Vector3D<float> CameraRight => camera?.Right ?? Vector3D<float>.UnitX;

        public void Update(double deltaSeconds)
        {
            // GL objects disposed from the UI thread (scene clear / replace / undo) are deleted here, on the
            // thread that owns the OpenGL context.
            RenderThreadDisposal.Drain();
            if (!_isInitialized) return;

            int w = SurfaceWidth;
            int h = SurfaceHeight;

            int total = TotalViewCount();
            int halfW = w / 2;
            int halfH = h / 2;

            camera.Width = total == 4 ? halfW : (total >= 2 ? halfW : w);
            camera.Height = total == 4 ? halfH : h;
            _camTop.Width = total >= 2 ? halfW : w;
            _camTop.Height = total >= 3 ? halfH : h;
            _camFront.Width = total >= 3 ? halfW : (total == 2 ? halfW : w);
            _camFront.Height = total == 4 ? halfH : (total == 3 ? halfH : h);
            _camRight.Width = total >= 2 ? halfW : w;
            _camRight.Height = total == 4 ? halfH : (total == 3 ? halfH : h);

            orbitController.Update(deltaSeconds);
            sceneService.Scene.Update(deltaSeconds);
            var animation = sceneService.Animation;
            if (animation != null)
            {
                animation.Update(deltaSeconds);
                if (animation.IsPlaying)
                    RequestRender();
            }

            var runtime = sceneService.ScriptRuntime;
            if (runtime != null && runtime.IsAdvancing)
            {
                // Clamp the step so a long idle gap before playback does not jump the script forward.
                if (runtime.Tick(Math.Min(deltaSeconds, 0.1)))
                    RequestRender();
            }
        }

        private static void CollectSceneObjects(IReadOnlyList<SceneObject> roots, List<SceneObject> destination)
        {
            foreach (var obj in roots)
            {
                destination.Add(obj);
                if (obj.Children.Count > 0)
                    CollectSceneObjects(obj.Children, destination);
            }
        }

        public void Render(double deltaSeconds)
        {
            RenderThreadDisposal.Drain();
            if (!_isInitialized) return;

            _frameDrawCalls = 0;
            GL gl = renderer.GetContext();
            // Scene.Objects is an immutable snapshot and SceneObject.Children is a copy-on-write snapshot, so the
            // UI thread may add / remove / reparent objects while this render-thread walk is in progress.
            var sceneObjects = new List<SceneObject>();
            CollectSceneObjects(sceneService.Scene.Objects, sceneObjects);

            foreach (var obj in sceneObjects)
            {
                // A regenerated parametric mesh replaces MeshBlueprint (and nulls Mesh);
                // release the old GPU buffers here on the GL thread and upload the new geometry.
                if (_uploadedMeshes.TryGetValue(obj, out var previous) &&
                    (!ReferenceEquals(previous.Blueprint, obj.MeshBlueprint) || !ReferenceEquals(previous.Gpu, obj.Mesh)))
                {
                    if (!ReferenceEquals(previous.Gpu, obj.Mesh))
                        previous.Gpu.Dispose();
                    _uploadedMeshes.Remove(obj);
                }
                if (obj.Mesh == null && obj.MeshBlueprint != null)
                {
                    var mesh = new Mesh(renderer, obj.MeshBlueprint.Vertices, obj.MeshBlueprint.Indices);
                    mesh.SetupAttributes(
                        _attribCache["In_Position"], _attribCache["In_Normal"],
                        _attribCache["In_Tangent"], _attribCache["In_Bitangent"],
                        _attribCache["In_Color"], _attribCache["In_TexCoord"]);
                    obj.Mesh = mesh;
                    _uploadedMeshes[obj] = (obj.MeshBlueprint, mesh);
                    // Keep MeshBlueprint: duplication, export and project save all
                    // need CPU-side geometry after the GPU upload.
                }
            }
            // Forget objects that left the scene (do not dispose their GPU mesh: undo may
            // re-add the same SceneObject with its Mesh handle intact).
            if (_uploadedMeshes.Count > sceneObjects.Count)
            {
                var present = new HashSet<SceneObject>(sceneObjects);
                var stale = _uploadedMeshes.Keys.Where(key => !present.Contains(key)).ToList();
                foreach (var key in stale)
                    _uploadedMeshes.Remove(key);
            }

            EnsureBatches(sceneObjects);
            RenderShadowMap(sceneObjects, gl);

            int w = SurfaceWidth;
            int h = SurfaceHeight;
            int total = TotalViewCount();

            if (total == 1)
            {
                RenderScene(0, 0, w, h, camera, sceneObjects, gl);
                if (gizmoPipeline != null && _axisMesh != null)
                    RenderAxisIndicator(gl, 0, 0);
                LastFrameDrawCalls = _frameDrawCalls;
                return;
            }

            int halfW = w / 2;
            int halfH = h / 2;

            if (total == 2)
            {
                var s = sceneService.Scene;
                Camera extraCam = s.ShowTopView ? _camTop : s.ShowFrontView ? _camFront : _camRight;
                RenderScene(0, 0, halfW, h, camera, sceneObjects, gl);
                if (gizmoPipeline != null && _axisMesh != null)
                    RenderAxisIndicator(gl, 0, 0);
                RenderScene(halfW, 0, halfW, h, extraCam, sceneObjects, gl);
            }
            else if (total == 3)
            {
                var s = sceneService.Scene;
                // Perspective on left, remaining two stacked on right
                var extras = new List<Camera>();
                if (s.ShowTopView) extras.Add(_camTop);
                if (s.ShowFrontView) extras.Add(_camFront);
                if (s.ShowRightView) extras.Add(_camRight);
                RenderScene(0, 0, halfW, h, camera, sceneObjects, gl);
                if (gizmoPipeline != null && _axisMesh != null)
                    RenderAxisIndicator(gl, 0, 0);
                RenderScene(halfW, halfH, halfW, halfH, extras[0], sceneObjects, gl);
                RenderScene(halfW, 0, halfW, halfH, extras[1], sceneObjects, gl);
            }
            else // total == 4
            {
                RenderScene(0, halfH, halfW, halfH, camera, sceneObjects, gl);
                if (gizmoPipeline != null && _axisMesh != null)
                    RenderAxisIndicator(gl, 0, halfH);
                RenderScene(halfW, halfH, halfW, halfH, _camTop, sceneObjects, gl);
                RenderScene(0, 0, halfW, halfH, _camFront, sceneObjects, gl);
                RenderScene(halfW, 0, halfW, halfH, _camRight, sceneObjects, gl);
            }
            LastFrameDrawCalls = _frameDrawCalls;
        }

        private void OnSceneChangedForBatches() => _batchesDirty = true;

        private void OnMeasurementsChanged()
        {
            _measurementsDirty = true;
            RequestRender();
        }

        /// <summary>Rebuild the overlay line list for committed + pending measurements.</summary>
        private void EnsureMeasureMesh()
        {
            if (!_measurementsDirty || !_gizmoInitialized || gizmoPipeline == null)
                return;
            _measurementsDirty = false;

            _measureMesh?.Dispose();
            _measureMesh = null;

            var overlay = sceneService.Measurements;
            var vertices = new List<Vertex>();
            void AddSegment(Vector3D<float> a, Vector3D<float> b)
            {
                var white = new Vector4D<float>(1f, 1f, 1f, 1f);
                vertices.Add(new Vertex(a, color: white));
                vertices.Add(new Vertex(b, color: white));
            }

            foreach (var segment in overlay.Segments)
                AddSegment(segment.A, segment.B);
            if (overlay.PendingA is { } pendingA && overlay.PreviewB is { } previewB)
                AddSegment(pendingA, previewB);

            if (vertices.Count == 0)
                return;
            var indices = new uint[vertices.Count];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = (uint)i;
            _measureMesh = CreateSimpleMesh(vertices.ToArray(), indices, _gizmoAttribCache);
        }

        private void ApplyMaterialValues(Vector4D<float> albedo, float metallic, float roughness,
            Vector3D<float> emissive, float emissiveIntensity, SurfaceDetail detail, float detailScale)
        {
            pbrPipeline.SetUniform("Albedo", albedo);
            pbrPipeline.SetUniform("Metallic", metallic);
            pbrPipeline.SetUniform("Roughness", roughness);
            pbrPipeline.SetUniform("Emissive", emissive);
            pbrPipeline.SetUniform("EmissiveIntensity", emissiveIntensity);
            pbrPipeline.SetUniform("Detail", (int)detail);
            pbrPipeline.SetUniform("DetailScale", detailScale);
        }

        private void DrawMeasurementOverlay(Camera cam, GL gl)
        {
            if (!_gizmoInitialized || gizmoPipeline == null) return;
            EnsureMeasureMesh();
            var overlay = sceneService.Measurements;
            if (_measureMesh == null && overlay.Segments.Count == 0 && !overlay.HasPending)
                return;

            var startColor = new Vector4D<float>(0.35f, 0.85f, 1f, 1f);
            var endColor = new Vector4D<float>(1f, 0.55f, 0.35f, 1f);
            gl.Disable(GLEnum.DepthTest);
            gizmoPipeline.Bind();
            gizmoPipeline.SetUniform("View", cam.View);
            gizmoPipeline.SetUniform("Projection", cam.Projection);

            if (_measureMesh != null)
            {
                gizmoPipeline.SetUniform("Model", Matrix4X4<float>.Identity);
                gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(1f, 0.82f, 0.20f, 1f));
                _measureMesh.Draw(GLEnum.Lines);
                _frameDrawCalls++;
            }

            if (_axisMesh != null)
            {
                void Marker(Vector3D<float> point, Vector4D<float> color)
                {
                    gizmoPipeline.SetUniform("Model", Matrix4X4.CreateScale(0.06f, 0.06f, 0.06f) * Matrix4X4.CreateTranslation(point));
                    gizmoPipeline.SetUniform("GizmoColor", color);
                    _axisMesh.Draw(GLEnum.Lines);
                }

                foreach (var segment in overlay.Segments)
                {
                    Marker(segment.A, startColor);
                    Marker(segment.B, endColor);
                }
                if (overlay.PendingA is { } a) Marker(a, startColor);
                if (overlay.PreviewB is { } b) Marker(b, endColor);
                _frameDrawCalls++;
            }

            gizmoPipeline.Unbind();
            gl.Enable(GLEnum.DepthTest);
        }

        /// <summary>
        /// Rebuild the merged draw batches when the scene changed. Selected objects and
        /// objects with animation tracks are kept unbatched so they can move freely.
        /// </summary>
        private void EnsureBatches(IReadOnlyList<SceneObject> sceneObjects)
        {
            if (!_batchesDirty && _batchPlan != null)
                return;

            foreach (var mesh in _batchMeshes)
                mesh.Dispose();
            _batchMeshes.Clear();

            var selected = sceneService.SelectedObject?.SceneObject;
            var runtime = sceneService.ScriptRuntime;
            _batchPlan = MeshBatcher.BuildPlan(sceneObjects, obj =>
            {
                if (ReferenceEquals(obj, selected))
                    return true;
                if (runtime != null)
                {
                    for (var current = obj; current != null; current = current.Parent)
                    {
                        if (runtime.MayAffect(current))
                            return true;
                    }
                }
                return sceneService.IsAnimatedOrDescendant(obj);
            });

            foreach (var batch in _batchPlan.Batches)
            {
                var mesh = new Mesh(renderer, batch.Vertices, batch.Indices);
                mesh.SetupAttributes(
                    _attribCache["In_Position"], _attribCache["In_Normal"],
                    _attribCache["In_Tangent"], _attribCache["In_Bitangent"],
                    _attribCache["In_Color"], _attribCache["In_TexCoord"]);
                _batchMeshes.Add(mesh);
            }

            _batchesDirty = false;
        }

        private void OnScenePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Scene.ShowTopView) ||
                e.PropertyName == nameof(Scene.ShowFrontView) ||
                e.PropertyName == nameof(Scene.ShowRightView) ||
                e.PropertyName == nameof(Scene.ShowGrid))
            {
                RequestRender();
            }
        }

        private void ClearViewport(int x, int y, int width, int height, GL gl)
        {
            gl.Viewport(x, y, (uint)width, (uint)height);
            gl.Scissor(x, y, (uint)width, (uint)height);
            gl.Enable(GLEnum.ScissorTest);
            gl.ClearColor(0.08f, 0.08f, 0.1f, 1.0f);
            gl.Clear((uint)GLEnum.ColorBufferBit | (uint)GLEnum.DepthBufferBit);
            gl.Disable(GLEnum.ScissorTest);
        }

        private void RenderAxisIndicator(GL gl, int vpOriginX, int vpOriginY)
        {
            int size = 100;
            int margin = 12;

            int ax = vpOriginX + margin;
            int ay = vpOriginY + margin;
            _frameDrawCalls++;

            gl.Viewport(ax, ay, (uint)size, (uint)size);
            gl.Scissor(ax, ay, (uint)size, (uint)size);
            gl.Enable(GLEnum.ScissorTest);
            gl.Clear((uint)GLEnum.DepthBufferBit);

            Vector3D<float> dir = Vector3D.Normalize(camera.Position - orbitController.Target);
            _axisCamera.SetPosition(dir.X * 3, dir.Y * 3, dir.Z * 3);
            _axisCamera.LookAt(Vector3D<float>.Zero);
            _axisCamera.Width = size;
            _axisCamera.Height = size;

            float s = 0.8f;
            gizmoPipeline!.Bind();
            gizmoPipeline.SetUniform("View", _axisCamera.View);
            gizmoPipeline.SetUniform("Projection", _axisCamera.Projection);

            GLEnum lineMode = GLEnum.Lines;
            gizmoPipeline.SetUniform("Model", Matrix4X4.CreateScale(s, s, s));
            gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(1, 0, 0, 1));
            _axisMesh!.Draw(lineMode);

            gizmoPipeline.SetUniform("Model", Matrix4X4.CreateRotationZ(MathF.PI / 2) * Matrix4X4.CreateScale(s, s, s));
            gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(0, 1, 0, 1));
            _axisMesh!.Draw(lineMode);

            gizmoPipeline.SetUniform("Model", Matrix4X4.CreateRotationY(-MathF.PI / 2) * Matrix4X4.CreateScale(s, s, s));
            gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(0, 0, 1, 1));
            _axisMesh!.Draw(lineMode);

            gizmoPipeline.Unbind();
            gl.Disable(GLEnum.ScissorTest);
        }

        private void RenderScene(int x, int y, int width, int height,
            Camera cam, IReadOnlyList<SceneObject> sceneObjects, GL gl)
        {
            gl.Viewport(x, y, (uint)width, (uint)height);
            gl.Scissor(x, y, (uint)width, (uint)height);
            gl.Enable(GLEnum.ScissorTest);

            gl.ClearColor(0.15f, 0.15f, 0.17f, 1.0f);
            gl.Clear((uint)GLEnum.ColorBufferBit | (uint)GLEnum.DepthBufferBit);

            var scene = sceneService.Scene;

            if (scene.ShowGrid && gridPipeline != null && gridMesh != null)
            {
                gl.Enable(GLEnum.Blend);
                gl.BlendFunc(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha);
                gl.Disable(GLEnum.CullFace);

                gridPipeline.Bind();
                gridPipeline.SetUniform("View", cam.View);
                gridPipeline.SetUniform("Projection", cam.Projection);
                gridPipeline.SetUniform("GridColor", scene.GridColor);
                gridPipeline.SetUniform("CameraPos", cam.Position);
                // GL_LINES: BuildGridMesh emits vertices in pairs, one segment per pair.
                // Mesh.Draw defaults to Triangles, which turns the whole grid into
                // degenerate slivers spanning unrelated vertices -- that is the
                // ragged grey blob the floor used to render as.
                gridMesh.Draw(GLEnum.Lines);
                _frameDrawCalls++;
                gridPipeline.Unbind();

                gl.Disable(GLEnum.Blend);
            }

            // 背面剔除：MeshFactory 生成的三角形绕序是朝外的，可以正常剔除背面。
            //
            // 实测依据（MinimalRenderProgram，清屏后逐像素比对，并读回 GL 状态）：
            //   CullFace 关闭   -> 覆盖 10.29%，覆盖区均值 rgb=( 92.0, 20.0, 20.0)
            //   CullFace(Back)  -> 覆盖 10.29%，均值 rgb=( 92.0, 20.0, 20.0)  与关闭时完全一致
            //   CullFace(Front) -> 覆盖 10.29%，均值 rgb=(201.9, 48.1, 48.1)  换成了远壳
            // 覆盖率三者相同是因为立方体是凸体，近壳与远壳轮廓几乎重合；
            // 真正的判据是"剔除背面与关闭剔除逐像素相同"，即近壳本就是正面，
            // 没有可见面被丢掉。GL 状态读回确认 CullFaceMode 确为 GL_BACK(1029)。
            //
            // 注：曾一度改成关闭剔除 + 在 PBR.frag 里用 gl_FrontFacing 翻转背面法线。
            // 那是在调试期临时给 Camera.View 加了 Transpose 的状态下测得的（cull_back
            // 覆盖 0%），当时误判成"绕序朝内"。View 转置回退、PBR.vert 法线恢复后
            // 重新实测，绕序本身一直是正确的，故保留背面剔除、也不用 gl_FrontFacing。
            gl.Enable(GLEnum.CullFace);
            gl.CullFace(GLEnum.Back);

            pbrPipeline.Bind();

            var section = sceneService.SectionPlane;
            pbrPipeline.SetUniform("ClipEnabled", section.Enabled ? 1 : 0);
            pbrPipeline.SetUniform("ClipPlane", section.ClipVector);

            var lighting = sceneService.Scene.Lighting;
            var directional = lighting.DirectionalLight;
            if (directional is { Enabled: true })
            {
                pbrPipeline.SetUniform("Light0Dir", Vector3D.Normalize(directional.Direction));
                pbrPipeline.SetUniform("Light0Color", directional.Color);
                pbrPipeline.SetUniform("Light0Intensity", directional.Intensity);
            }
            else
            {
                pbrPipeline.SetUniform("Light0Dir", Vector3D.Normalize(FallbackLightDirection));
                pbrPipeline.SetUniform("Light0Color", new Vector3D<float>(1.0f, 0.90f, 0.78f));
                pbrPipeline.SetUniform("Light0Intensity", 3.4f);
            }

            var pointLights = lighting.PointLights.Where(l => l.Enabled).Take(4).ToList();
            pbrPipeline.SetUniform("PointLightCount", pointLights.Count);
            for (int i = 0; i < pointLights.Count; i++)
            {
                var point = pointLights[i];
                pbrPipeline.SetUniform($"PointLightPositions[{i}]", point.Position);
                pbrPipeline.SetUniform($"PointLightColors[{i}]", point.Color);
                pbrPipeline.SetUniform($"PointLightIntensities[{i}]", point.Intensity);
            }

            pbrPipeline.SetUniform("CameraPos", cam.Position);
            pbrPipeline.SetUniform("AmbientIntensity", Math.Clamp(lighting.Ambient.Intensity, 0f, 4f));
            pbrPipeline.SetUniform("Exposure", 1.0f);
            bool detailEnabled = sceneService.RenderQuality.ProceduralDetail;

            // Directional shadow map: bind on texture unit 2 (unit 0/1 are albedo/normal maps).
            pbrPipeline.SetUniform("ShadowEnabled", _shadowsAvailable ? 1 : 0);
            pbrPipeline.SetUniform("ShadowStrength", _shadowStrength);
            pbrPipeline.SetUniform("ShadowTexelSize", 1f / Math.Max(1, _shadowMapSize));
            pbrPipeline.SetUniform("LightViewProj", _lightViewProj);
            if (_shadowMapReady)
            {
                gl.ActiveTexture(GLEnum.Texture2);
                gl.BindTexture(GLEnum.Texture2D, _shadowTexture);
                pbrPipeline.SetUniform("ShadowMap", 2);
            }

            // Reference marker at origin, lit by the same pipeline.
            if (_originMarkerMesh != null)
            {
                var originMat = Matrix4X4.CreateScale(0.05f, 0.05f, 0.05f);
                pbrPipeline.SetUniform("Model", originMat);
                pbrPipeline.SetUniform("ObjectToWorld", originMat);
                pbrPipeline.SetUniform("WorldToObject", originMat.Invert());
                pbrPipeline.SetUniform("ObjectToClip", originMat * cam.View * cam.Projection);
                ApplyMaterialValues(new Vector4D<float>(0.3f, 0.3f, 0.3f, 1f), 0f, 0.9f,
                    Vector3D<float>.Zero, 0f, SurfaceDetail.None, 1f);
                pbrPipeline.SetUniform("HasAlbedoMap", 0);
                pbrPipeline.SetUniform("HasNormalMap", 0);
                _originMarkerMesh.Draw();
                _frameDrawCalls++;
            }

            // Static same-material geometry is merged into world-space batches: one draw call per batch.
            if (_batchPlan != null && _batchPlan.Batches.Count > 0)
            {
                var identity = Matrix4X4<float>.Identity;
                pbrPipeline.SetUniform("Model", identity);
                pbrPipeline.SetUniform("View", cam.View);
                pbrPipeline.SetUniform("Projection", cam.Projection);
                pbrPipeline.SetUniform("ObjectToWorld", identity);
                pbrPipeline.SetUniform("ObjectToClip", cam.View * cam.Projection);
                pbrPipeline.SetUniform("WorldToObject", identity);
                pbrPipeline.SetUniform("HasAlbedoMap", 0);
                pbrPipeline.SetUniform("HasNormalMap", 0);
                int batchCount = Math.Min(_batchPlan.Batches.Count, _batchMeshes.Count);
                for (int i = 0; i < batchCount; i++)
                {
                    var batch = _batchPlan.Batches[i];
                    pbrPipeline.SetUniform("Albedo", batch.Material.Albedo);
                    pbrPipeline.SetUniform("Metallic", batch.Material.Metallic);
                    pbrPipeline.SetUniform("Roughness", batch.Material.Roughness);
                    pbrPipeline.SetUniform("Emissive", batch.Material.Emissive);
                    pbrPipeline.SetUniform("EmissiveIntensity", batch.Material.EmissiveIntensity);
                    pbrPipeline.SetUniform("Detail", detailEnabled ? (int)batch.Material.Detail : 0);
                    pbrPipeline.SetUniform("DetailScale", batch.Material.DetailScale);
                    _batchMeshes[i].Draw();
                    _frameDrawCalls++;
                }
            }

            foreach (var obj in _batchPlan?.Unbatched ?? sceneObjects)
            {
                if (!obj.Active || obj.Mesh == null) continue;

                Matrix4X4<float> m = obj.Transform.WorldMatrix;

                // 合成顺序：model * view * projection。
                //
                // 由 MatrixSweepProgram 在 GPU 上穷举 8 种组合
                // （transpose × View 是否转置 × 四种乘法顺序）后确定：
                // 本组合下各向同性的球在屏幕上宽高比 = 1.04（正圆），
                // 其余组合均为 0.01~1.01 的压扁或完全不可见。
                Matrix4X4<float> objectToClip = m * cam.View * cam.Projection;

                // 法线矩阵。PBR.vert 对 WorldToObject 做 transpose 后再乘法线，
                // 因此这里传行向量约定下的逆矩阵即可。
                Matrix4X4<float> normalMatrix = m.Invert();

                pbrPipeline.SetUniform("Model", m);
                pbrPipeline.SetUniform("View", cam.View);
                pbrPipeline.SetUniform("Projection", cam.Projection);
                pbrPipeline.SetUniform("ObjectToWorld", m);
                pbrPipeline.SetUniform("ObjectToClip", objectToClip);
                pbrPipeline.SetUniform("WorldToObject", normalMatrix);

                var material = obj.Material;
                ApplyMaterialValues(
                    material?.Albedo ?? new Vector4D<float>(1.0f, 0.5f, 0.2f, 1.0f),
                    material?.Metallic ?? 0.1f,
                    material?.Roughness ?? 0.5f,
                    material?.Emissive ?? Vector3D<float>.Zero,
                    material?.EmissiveIntensity ?? 0f,
                    detailEnabled ? (material?.Detail ?? SurfaceDetail.None) : SurfaceDetail.None,
                    material?.DetailScale ?? 1f);

                var albedoTexture = LoadTexture(material?.AlbedoMapPath);
                var normalTexture = LoadTexture(material?.NormalMapPath);
                pbrPipeline.SetUniform("HasAlbedoMap", albedoTexture != null ? 1 : 0);
                if (albedoTexture != null)
                    pbrPipeline.SetUniform("AlbedoMap", 0, albedoTexture);
                pbrPipeline.SetUniform("HasNormalMap", normalTexture != null ? 1 : 0);
                if (normalTexture != null)
                    pbrPipeline.SetUniform("NormalMap", 1, normalTexture);

                obj.Mesh.Draw();
                _frameDrawCalls++;
            }

            pbrPipeline.Unbind();
            gl.Disable(GLEnum.CullFace);

            DrawSelectionOutline(cam, sceneService.SelectedObject, new Vector4D<float>(0.30f, 0.56f, 1f, 1f), gl);
            var hoveredObject = sceneService.HoveredObject;
            if (hoveredObject != null && !ReferenceEquals(hoveredObject, sceneService.SelectedObject))
                DrawSelectionOutline(cam, hoveredObject, new Vector4D<float>(1f, 1f, 1f, 0.45f), gl);

            if (gizmoPipeline != null && _gizmoInitialized && sceneService.SelectedObject != null)
            {
                RenderGizmoForCamera(cam, gl);
            }

            DrawMeasurementOverlay(cam, gl);
            DrawSectionPlane(cam, gl);

            if (sceneService.ShowSelectionDimensions && sceneService.SelectedObject != null &&
                PickingService.GetWorldBounds(sceneService.SelectedObject) is { } selectionBounds)
            {
                DrawDimensionOverlay(cam, selectionBounds, gl);
            }

            gl.Disable(GLEnum.ScissorTest);
        }

        private unsafe Texture? LoadTexture(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;

            if (_textureCache.TryGetValue(path, out var cached))
                return cached;

            try
            {
                var image = ImageResult.FromMemory(File.ReadAllBytes(path), ColorComponents.RedGreenBlueAlpha);
                if (image == null || image.Data == null || image.Width <= 0 || image.Height <= 0)
                    return null;

                var texture = new Texture(renderer);
                fixed (byte* pixels = image.Data)
                {
                    texture.Write((uint)image.Width, (uint)image.Height, pixels, isAlpha: true);
                }

                _textureCache[path] = texture;
                return texture;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SimpleDrawingService] Failed to load texture '{path}': {ex.Message}");
                return null;
            }
        }

        /// <summary>Release GPU resources owned by the drawing service.</summary>
        public void Unload()
        {
            RenderThreadDisposal.Drain();
            if (!_isInitialized)
                return;

            pbrPipeline?.Dispose();
            gridPipeline?.Dispose();
            gizmoPipeline?.Dispose();
            shadowPipeline?.Dispose();
            shadowPipeline = null;
            DestroyShadowMap(renderer.GetContext());

            gridMesh?.Dispose();
            _axisMesh?.Dispose();
            _originMarkerMesh?.Dispose();
            _gizmoMeshTranslateX?.Dispose();
            _gizmoMeshTranslateY?.Dispose();
            _gizmoMeshTranslateZ?.Dispose();
            _gizmoMeshRotateX?.Dispose();
            _gizmoMeshRotateY?.Dispose();
            _gizmoMeshRotateZ?.Dispose();
            _gizmoMeshScaleX?.Dispose();
            _gizmoMeshScaleY?.Dispose();
            _gizmoMeshScaleZ?.Dispose();
            _gizmoMeshPlaneXY?.Dispose();
            _gizmoMeshPlaneXZ?.Dispose();
            _gizmoMeshPlaneYZ?.Dispose();
            _gizmoMeshPlaneXY = _gizmoMeshPlaneXZ = _gizmoMeshPlaneYZ = null;
            _selectionBoxMesh?.Dispose();
            _selectionBoxMesh = null;
            _sectionPlaneMesh?.Dispose();
            _sectionPlaneMesh = null;
            _dimensionMeshX?.Dispose();
            _dimensionMeshY?.Dispose();
            _dimensionMeshZ?.Dispose();
            _dimensionMeshX = _dimensionMeshY = _dimensionMeshZ = null;
            _dimensionBounds = null;

            foreach (var mesh in _batchMeshes)
                mesh.Dispose();
            _batchMeshes.Clear();
            _batchPlan = null;
            _batchesDirty = true;

            foreach (var texture in _textureCache.Values)
                texture.Dispose();
            _textureCache.Clear();

            sceneService.Scene.PropertyChanged -= OnScenePropertyChanged;
            sceneService.SceneChanged -= OnSceneChangedForBatches;
            sceneService.RenderStateChanged -= OnSceneChangedForBatches;
            sceneService.Measurements.Changed -= OnMeasurementsChanged;
            _measureMesh?.Dispose();
            _measureMesh = null;
            _uploadedMeshes.Clear();
            _isInitialized = false;
        }

        private void RenderGizmoForCamera(Camera cam, GL gl)
        {
            if (!_gizmoInitialized || sceneService.SelectedObject == null) return;

            var obj = sceneService.SelectedObject.SceneObject;
            var world = obj.Transform.WorldMatrix;
            Vector3D<float> pos = new(world.M41, world.M42, world.M43);

            float dist = Vector3D.Distance(cam.Position, pos);
            float scale = dist * 0.15f;

            _frameDrawCalls++;
            var gizmoMode = sceneService.GizmoMode;
            // Local space (and the scale gizmo, which always scales local axes) rotates
            // the gizmo with the object; world space keeps it aligned to global axes.
            var orientation = sceneService.GizmoSpace == GizmoSpace.Local || gizmoMode == GizmoMode.Scale
                ? GizmoMath.GetRotationMatrix(world)
                : Matrix4X4<float>.Identity;
            Matrix4X4<float> m = Matrix4X4.CreateScale(scale, scale, scale) * orientation * Matrix4X4.CreateTranslation(pos);

            gizmoPipeline!.Bind();
            gizmoPipeline.SetUniform("View", cam.View);
            gizmoPipeline.SetUniform("Projection", cam.Projection);
            gizmoPipeline.SetUniform("Model", m);

            // Gizmos are an overlay: draw them on top of the mesh so the arrows and
            // plane handles stay visible when the selected object encloses its origin.
            // Bind() enables depth testing, so disable it after binding the pipeline.
            gl.Disable(GLEnum.DepthTest);

            if (gizmoMode == GizmoMode.Translate)
            {
                if (_gizmoMeshTranslateX != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(1, 0, 0, 1));
                    // GL_LINES: the translate arrows are segment pairs, not triangles.
                    _gizmoMeshTranslateX.Draw(GLEnum.Lines);
                }

                if (_gizmoMeshTranslateY != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(0, 1, 0, 1));
                    _gizmoMeshTranslateY.Draw(GLEnum.Lines);
                }

                if (_gizmoMeshTranslateZ != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(0, 0, 1, 1));
                    _gizmoMeshTranslateZ.Draw(GLEnum.Lines);
                }

                // Plane handles: XY (blue, normal Z), XZ (green, normal Y), YZ (red, normal X).
                if (_gizmoMeshPlaneXY != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(0, 0, 1, 1));
                    _gizmoMeshPlaneXY.Draw(GLEnum.LineLoop);
                }

                if (_gizmoMeshPlaneXZ != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(0, 1, 0, 1));
                    _gizmoMeshPlaneXZ.Draw(GLEnum.LineLoop);
                }

                if (_gizmoMeshPlaneYZ != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(1, 0, 0, 1));
                    _gizmoMeshPlaneYZ.Draw(GLEnum.LineLoop);
                }
            }
            else if (gizmoMode == GizmoMode.Rotate)
            {
                if (_gizmoMeshRotateX != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(1, 0, 0, 1));
                    _gizmoMeshRotateX.Draw(GLEnum.LineLoop);
                }

                if (_gizmoMeshRotateY != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(0, 1, 0, 1));
                    _gizmoMeshRotateY.Draw(GLEnum.LineLoop);
                }

                if (_gizmoMeshRotateZ != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(0, 0, 1, 1));
                    _gizmoMeshRotateZ.Draw(GLEnum.LineLoop);
                }
            }
            else if (gizmoMode == GizmoMode.Scale)
            {
                if (_gizmoMeshScaleX != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(1, 0, 0, 1));
                    // GL_LINES: the scale handles are a shaft segment plus a wireframe cube
                    // whose corners are stored in edge order.
                    _gizmoMeshScaleX.Draw(GLEnum.Lines);
                }

                if (_gizmoMeshScaleY != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(0, 1, 0, 1));
                    _gizmoMeshScaleY.Draw(GLEnum.Lines);
                }

                if (_gizmoMeshScaleZ != null)
                {
                    gizmoPipeline.SetUniform("GizmoColor", new Vector4D<float>(0, 0, 1, 1));
                    _gizmoMeshScaleZ.Draw(GLEnum.Lines);
                }
            }

            gizmoPipeline.Unbind();
            gl.Enable(GLEnum.DepthTest);
        }

        private bool _orbitSuspended;

        /// <summary>While a gizmo drag is active the orbit controller is paused.</summary>
        public void SuspendOrbit(bool suspend)
        {
            _orbitSuspended = suspend;
            if (suspend)
            {
                _isMouseDown = false;
                _isRightMouseDown = false;
            }
        }

        public void OnMouseDown(float x, float y)
        {
            if (_orbitSuspended) return;
            _isMouseDown = true;
            _lastMouseX = x;
            _lastMouseY = y;
            RequestRender();
        }

        public void OnMouseUp()
        {
            _isMouseDown = false;
        }

        private bool _isRightMouseDown = false;

        public void OnMouseMove(float x, float y)
        {
            if (!_isMouseDown || _orbitSuspended) return;

            // Simple heuristic: if right button is held, pan; otherwise orbit.
            // In a real app we'd track actual button state from event args.
            if (_isRightMouseDown)
            {
                orbitController.Pan(x - _lastMouseX, y - _lastMouseY);
            }
            else
            {
                orbitController.Orbit(x - _lastMouseX, y - _lastMouseY);
            }

            _lastMouseX = x;
            _lastMouseY = y;
            RequestRender();
        }

        public void OnRightMouseDown(float x, float y)
        {
            if (_orbitSuspended) return;
            _isRightMouseDown = true;
            OnMouseDown(x, y);
        }

        public void OnRightMouseUp()
        {
            _isRightMouseDown = false;
            OnMouseUp();
        }

        public void OnScroll(float delta)
        {
            orbitController.Zoom(delta * 2);
            RequestRender();
        }

        public void Orbit(float dx, float dy)
        {
            orbitController.Orbit(dx, dy);
            RequestRender();
        }

        public void Pan(float dx, float dy)
        {
            orbitController.Pan(dx, dy);
            RequestRender();
        }

        public void Zoom(float delta)
        {
            orbitController.Zoom(delta * 2);
            RequestRender();
        }
    }
}
