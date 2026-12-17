using System;
using System.Collections.Generic;
using Godot;
using PurrKitchen.Core;
using PurrKitchen.UI;

namespace PurrKitchen.World
{
    /// <summary>
    /// A single cat in the 3D room. Movement/animation is driven by GameWorld.
    /// Mesh/animations come from the Kenney cube-pets GLB (idle/walk clips).
    /// </summary>
    public partial class CatActor : Node3D
    {
        public string InstanceId;
        public string Personality = "Curious";
        public Vector3 Target;
        public bool HasTarget;
        public float WaitTimer;
        public float Phase;
        public AnimationPlayer Anim;
        public string CurrentAnim = "";

        public void PlayAnim(string part)
        {
            if (Anim == null) return;
            string found = null;
            foreach (var a in Anim.GetAnimationList())
            {
                string n = a.ToString().ToLowerInvariant();
                if (n.Contains(part)) { found = a.ToString(); break; }
            }
            if (found == null && Anim.GetAnimationList().Length > 0) found = Anim.GetAnimationList()[0].ToString();
            if (found != null && found != CurrentAnim)
            {
                CurrentAnim = found;
                Anim.Play(found);
            }
        }

        public float Speed => Personality switch
        {
            "Zoomies" => 1.5f,
            "Sleepy" => 0.35f,
            "Royal" => 0.55f,
            "Foodie" => 0.8f,
            _ => 0.9f
        };
    }

    /// <summary>
    /// Cozy diorama presentation layer (spec §5): angled orbit camera, kitchen,
    /// avatar cooking animation, wandering/waiting/eating cats, placed furniture,
    /// edit-mode ghost + picking. All assets load through AssetPath so models
    /// can be swapped by changing one map entry; missing models fall back to
    /// tinted primitives.
    /// </summary>
    public partial class GameWorld : Node3D
    {
        public enum WorldCatMode { Wander, Waiting, Eating }
        public enum AvatarAnimMode { Idle, Chop, Stir, Plate, Happy, Sad }

        public event Action<int> PlacedPicked;
        public bool EditPickEnabled;
        public bool ReducedMotion;

        // Asset-library map: item/model key -> res:// path (placeholder-asset swap point).
        private static readonly Dictionary<string, string> AssetPaths = new Dictionary<string, string>
        {
            ["avatar"] = "res://assets/models/avatar/avatar-idle.glb",
            ["avatar_attack"] = "res://assets/models/avatar/avatar-attack.glb",
            ["cat"] = "res://assets/models/cats/animal-cat.glb",
            ["tiger"] = "res://assets/models/cats/animal-tiger.glb",
            ["lion"] = "res://assets/models/cats/animal-lion.glb",
            ["sofa"] = "res://assets/models/furniture/loungeSofa.glb",
            ["sofa_long"] = "res://assets/models/furniture/loungeSofaLong.glb",
            ["lounge_chair"] = "res://assets/models/furniture/loungeChair.glb",
            ["table"] = "res://assets/models/furniture/table.glb",
            ["table_glass"] = "res://assets/models/furniture/tableCoffeeGlass.glb",
            ["chair"] = "res://assets/models/furniture/chair.glb",
            ["rug_round"] = "res://assets/models/furniture/rugRound.glb",
            ["rug_square"] = "res://assets/models/furniture/rugSquare.glb",
            ["plant"] = "res://assets/models/furniture/plantSmall2.glb",
            ["plant_tall"] = "res://assets/models/furniture/plantSmall3.glb",
            ["lamp_floor"] = "res://assets/models/furniture/lampRoundFloor.glb",
            ["bookcase"] = "res://assets/models/furniture/bookcaseOpen.glb",
            ["desk"] = "res://assets/models/furniture/desk.glb",
            ["cat_bed"] = "res://assets/models/furniture/bedSingle.glb",
            ["kitchen_stove"] = "res://assets/models/furniture/kitchenStove.glb",
            ["kitchen_fridge"] = "res://assets/models/furniture/kitchenFridge.glb",
            ["kitchen_cabinet"] = "res://assets/models/furniture/kitchenCabinet.glb",
            ["kitchen_sink"] = "res://assets/models/furniture/kitchenSink.glb",
            ["kitchen_microwave"] = "res://assets/models/furniture/kitchenMicrowave.glb",
            ["bowl"] = "res://assets/models/food/bowl.glb",
            ["fish"] = "res://assets/models/food/fish.glb",
            ["cake"] = "res://assets/models/food/cake.glb",
        };

        public const float Cell = 0.75f;
        private GameService _svc;
        private Camera3D _cam;
        private Node3D _roomRoot, _placedRoot, _catRoot, _avatar, _ghost;
        private readonly System.Collections.Generic.List<Node3D> _knives = new System.Collections.Generic.List<Node3D>();
        private readonly System.Collections.Generic.List<Node3D> _spoons = new System.Collections.Generic.List<Node3D>();
        private readonly System.Collections.Generic.List<(Vector3 Pos, float R)> _placedObstacles = new System.Collections.Generic.List<(Vector3, float)>();
        private readonly System.Collections.Generic.List<(Vector3 Pos, float R)> _staticObstacles = new System.Collections.Generic.List<(Vector3, float)>();
        private Vector3 _counterCenter; private Vector2 _counterHalf; private bool _userZoomed;
        private AnimationPlayer _avatarIdleAnim, _avatarAttackAnim;
        private Node3D _avatarIdleModel, _avatarAttackModel;
        private GpuParticles3D _steam, _sparkles;
        private readonly Dictionary<string, CatActor> _cats = new Dictionary<string, CatActor>();
        private WorldCatMode _catMode = WorldCatMode.Wander;
        private AvatarAnimMode _avatarMode = AvatarAnimMode.Idle;
        private float _yaw = 0.15f, _pitch = 0.62f, _dist = 10.5f;
        private float _t;
        private int _lastGrid = -1, _lastTier = -1;
        private string _lastWall = "", _lastFloor = "", _lastOutfit = "";
        private readonly Dictionary<int, Vector2> _touches = new Dictionary<int, Vector2>();
        private Vector2 _touchStart;
        private bool _touchActive;
        private readonly Random _rng = new Random(7);

        public void Setup(GameService svc)
        {
            _svc = svc;
            // Soft ambient environment
            var we = new WorldEnvironment();
            var env = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = ThemeFactory.DeepPurple,
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color("#8E7BC0"),
                AmbientLightEnergy = 0.55f,
                TonemapMode = Godot.Environment.ToneMapper.Linear
            };
            we.Environment = env;
            AddChild(we);

            // Shadows off: the back wall would shadow the whole room and it saves mobile GPU.
            var sun = new DirectionalLight3D { Rotation = new Vector3(-0.9f, -0.5f, 0), LightEnergy = 0.85f, ShadowEnabled = false };
            AddChild(sun);
            var warm = new OmniLight3D { LightColor = ThemeFactory.Peach, LightEnergy = 0.7f, OmniRange = 7 };
            warm.Position = new Vector3(0, 2.4f, -1.5f);
            warm.LightEnergy = 0.45f;
            warm.Name = "KitchenWarmth";
            AddChild(warm);

            _roomRoot = new Node3D { Name = "Room" }; AddChild(_roomRoot);
            _placedRoot = new Node3D { Name = "Placed" }; AddChild(_placedRoot);
            _catRoot = new Node3D { Name = "Cats" }; AddChild(_catRoot);

            _cam = new Camera3D { Fov = 52, Current = true };
            AddChild(_cam);
            UpdateCamera();

            BuildAvatar();
            BuildParticles();
            RefreshFromState();
        }

        // ---- model loading / fitting ----------------------------------------
        public Node3D LoadModel(string key, double targetHeight, Color? tint = null, Vector2? footprint = null, int colliderIndex = -1)
        {
            var root = new Node3D();
            if (key == "cat_bed")
            {
                // Proper little cat bed: round cushion + rim + pillow (not a human bed!).
                var rimColor = (tint.HasValue && tint.Value.Luminance < 0.85f) ? tint.Value : ThemeFactory.Lavender;
                var baseC = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.34f, BottomRadius = 0.37f, Height = 0.13f }, MaterialOverride = Mat(new Color("#B9A3D9")), Position = new Vector3(0, 0.065f, 0) };
                root.AddChild(baseC);
                var rim = new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 0.24f, OuterRadius = 0.36f, Rings = 24, RingSegments = 12 }, MaterialOverride = Mat(rimColor), Position = new Vector3(0, 0.14f, 0) };
                root.AddChild(rim);
                var cushion = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.26f, Height = 0.52f }, MaterialOverride = Mat(new Color("#FFF1DC")), Position = new Vector3(0, 0.12f, 0) };
                cushion.Scale = new Vector3(1, 0.45f, 1);
                root.AddChild(cushion);
                var pillow = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.09f, Height = 0.18f }, MaterialOverride = Mat(ThemeFactory.Mint), Position = new Vector3(0.17f, 0.2f, 0.13f) };
                pillow.Scale = new Vector3(1.3f, 0.55f, 1);
                pillow.Rotation = new Vector3(0, 0.5f, 0);
                root.AddChild(pillow);
                if (footprint.HasValue && colliderIndex >= 0)
                {
                    var body = new StaticBody3D { CollisionLayer = 2, CollisionMask = 0 };
                    body.SetMeta("placed_index", colliderIndex);
                    var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(footprint.Value.X, 0.4f, footprint.Value.Y) }, Position = new Vector3(0, 0.2f, 0) };
                    body.AddChild(shape); root.AddChild(body);
                }
                return root;
            }
            Node3D inner = null;
            if (AssetPaths.TryGetValue(key ?? "", out var path) && ResourceLoader.Exists(path))
            {
                var scene = GD.Load<PackedScene>(path);
                if (scene != null) inner = scene.Instantiate<Node3D>();
            }
            if (inner == null && string.IsNullOrEmpty(key))
            {
                // Toy mouse placeholder: little sphere body + ears + tail (swap for a GLB later).
                inner = new Node3D();
                var bodyCol = ThemeFactory.Lavender;
                var body = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.16f, Height = 0.32f }, MaterialOverride = Mat(bodyCol) };
                body.Scale = new Vector3(1.25f, 0.8f, 0.9f);
                body.Position = new Vector3(0, 0.1f, 0);
                inner.AddChild(body);
                foreach (float sx in new[] { -0.09f, 0.09f })
                {
                    var ear = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.055f, Height = 0.11f }, MaterialOverride = Mat(ThemeFactory.Peach) };
                    ear.Position = new Vector3(sx, 0.24f, 0.05f);
                    inner.AddChild(ear);
                }
                var tail = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.015f, BottomRadius = 0.015f, Height = 0.3f }, MaterialOverride = Mat(ThemeFactory.Peach) };
                tail.Position = new Vector3(-0.22f, 0.08f, -0.1f);
                tail.Rotation = new Vector3(0, 0, 1.2f);
                inner.AddChild(tail);
                root.AddChild(inner);
            }
            else if (inner == null)
            {
                // Fallback primitive (placeholder-asset system): tinted box so layout still reads.
                inner = new Node3D();
                var mi = new MeshInstance3D();
                var box = new BoxMesh { Size = new Vector3(0.7f, Mathf.Max(0.15f, (float)targetHeight), 0.7f) };
                mi.Mesh = box;
                var mat = new StandardMaterial3D { AlbedoColor = tint ?? ThemeFactory.Lavender, Roughness = 0.9f };
                mi.MaterialOverride = mat;
                mi.Position = new Vector3(0, Mathf.Max(0.15f, (float)targetHeight) / 2f, 0);
                inner.AddChild(mi);
                root.AddChild(inner);
            }
            else
            {
                var aabb = ComputeAabb(inner);
                double h = Math.Max(0.001, aabb.Size.Y);
                float s = targetHeight > 0 ? (float)(targetHeight / h) : 1f;
                var center = new Vector3(aabb.Position.X + aabb.Size.X / 2f, aabb.Position.Y, aabb.Position.Z + aabb.Size.Z / 2f);
                var holder = new Node3D { Position = -center };
                holder.AddChild(inner);
                root.AddChild(holder);
                root.Scale = new Vector3(s, s, s);
                if (tint.HasValue) ApplyTint(holder, tint.Value);
            }
            if (footprint.HasValue && colliderIndex >= 0)
            {
                var body = new StaticBody3D { CollisionLayer = 2, CollisionMask = 0 };
                body.SetMeta("placed_index", colliderIndex);
                var shape = new CollisionShape3D();
                var boxShape = new BoxShape3D { Size = new Vector3(footprint.Value.X, 1f, footprint.Value.Y) };
                shape.Shape = boxShape;
                shape.Position = new Vector3(0, 0.5f, 0);
                body.AddChild(shape);
                root.AddChild(body);
            }
            return root;
        }

        private static Aabb ComputeAabb(Node3D root)
        {
            var result = new Aabb();
            bool any = false;
            Collect(root, Transform3D.Identity, ref result, ref any);
            return any ? result : new Aabb(new Vector3(-0.5f, 0, -0.5f), new Vector3(1, 1, 1));
        }

        private static void Collect(Node3D node, Transform3D parent, ref Aabb acc, ref bool any)
        {
            var local = parent * node.Transform;
            if (node is MeshInstance3D mi && mi.Mesh != null)
            {
                var a = mi.Mesh.GetAabb();
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3(
                        (i & 1) == 0 ? a.Position.X : a.Position.X + a.Size.X,
                        (i & 2) == 0 ? a.Position.Y : a.Position.Y + a.Size.Y,
                        (i & 4) == 0 ? a.Position.Z : a.Position.Z + a.Size.Z);
                    var w = local * corner;
                    if (!any) { acc = new Aabb(w, Vector3.Zero); any = true; }
                    else acc = acc.Expand(w);
                }
            }
            foreach (var c in node.GetChildren()) if (c is Node3D cn) Collect(cn, local, ref acc, ref any);
        }

        private static void ApplyTint(Node3D root, Color tint)
        {
            foreach (var n in root.GetChildren())
            {
                if (n is MeshInstance3D mi)
                {
                    if (mi.Mesh == null) continue;
                    for (int i = 0; i < mi.Mesh.GetSurfaceCount(); i++)
                    {
                        var m = mi.GetActiveMaterial(i) as BaseMaterial3D;
                        if (m == null) continue;
                        var dup = (BaseMaterial3D)m.Duplicate();
                        dup.AlbedoColor = new Color(dup.AlbedoColor.R * tint.R * 1.45f, dup.AlbedoColor.G * tint.G * 1.45f, dup.AlbedoColor.B * tint.B * 1.45f, dup.AlbedoColor.A);
                        mi.SetSurfaceOverrideMaterial(i, dup);
                    }
                }
                if (n is Node3D cn) ApplyTint(cn, tint);
            }
        }

        /// <summary>Flat recolor (Kenney furniture is flat-shaded anyway): replaces albedo on every mesh.</summary>
        public static void ApplySolidColor(Node3D root, Color color)
        {
            foreach (var n in root.GetChildren())
            {
                if (n is MeshInstance3D mi) mi.MaterialOverride = Mat(color, 0.95f);
                if (n is Node3D cn) ApplySolidColor(cn, color);
            }
        }

        private static StandardMaterial3D Mat(Color c, float rough = 0.9f) =>
            new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

        private static MeshInstance3D Box(Vector3 size, Vector3 pos, Color color, string name = "")
        {
            var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = Mat(color), Position = pos };
            if (!string.IsNullOrEmpty(name)) mi.Name = name;
            return mi;
        }

        // ---- room --------------------------------------------------------------
        private void BuildRoom()
        {
            foreach (var c in _roomRoot.GetChildren()) c.QueueFree();
            int grid = _svc.GridSize;
            float w = grid * Cell, d = grid * Cell;
            var wallColor = ThemeFactory.Hex(_svc.Data.Item(_svc.State.WallpaperId)?.Tint ?? "#C9B8E8", ThemeFactory.Lavender);
            // Seasonal accent (spec §4): bunting color follows the month.
            var seasonColors = new[]
            {
                new Color("#FFB88C"), new Color("#F2B8D8"), new Color("#7FD6A4"), new Color("#B8F0C0"),
                new Color("#7FD6A4"), new Color("#FFD98C"), new Color("#FFB88C"), new Color("#FFC46B"),
                new Color("#FFB88C"), new Color("#FF9AA8"), new Color("#C9A8E8"), new Color("#B8D8FF")
            };
            var season = seasonColors[Math.Clamp(DateTime.Now.Month - 1, 0, 11)];

            var floorColor = ThemeFactory.Hex(_svc.Data.Item(_svc.State.FloorId)?.Tint ?? "#D9A066", new Color("#D9A066"));
            // Floor planks: alternating subtle strips read nicely low-poly.
            for (int i = 0; i < grid; i++)
                _roomRoot.AddChild(Box(new Vector3(w, 0.18f, Cell), new Vector3(0, -0.09f, -d / 2 + Cell * (i + 0.5f)),
                    i % 2 == 0 ? floorColor : floorColor.Darkened(0.07f)));
            // Back + left walls (diorama: camera looks into the corner)
            _roomRoot.AddChild(Box(new Vector3(w + 0.3f, 2.7f, 0.16f), new Vector3(0, 1.35f, -d / 2 - 0.08f), wallColor));
            _roomRoot.AddChild(Box(new Vector3(0.16f, 2.7f, d + 0.3f), new Vector3(-w / 2 - 0.08f, 1.35f, 0), wallColor.Darkened(0.08f)));
            // Window with evening glow + frame
            _roomRoot.AddChild(Box(new Vector3(1.5f, 1.1f, 0.06f), new Vector3(-w / 2 + 1.5f, 1.7f, -d / 2 + 0.03f), new Color("#FFE9B8")));
            _roomRoot.AddChild(Box(new Vector3(1.66f, 0.1f, 0.08f), new Vector3(-w / 2 + 1.5f, 2.28f, -d / 2 + 0.04f), ThemeFactory.Cream));
            _roomRoot.AddChild(Box(new Vector3(1.66f, 0.1f, 0.08f), new Vector3(-w / 2 + 1.5f, 1.12f, -d / 2 + 0.04f), ThemeFactory.Cream));
            _roomRoot.AddChild(Box(new Vector3(0.08f, 1.1f, 0.08f), new Vector3(-w / 2 + 1.5f, 1.7f, -d / 2 + 0.04f), ThemeFactory.Cream));
            _roomRoot.AddChild(Box(new Vector3(1.5f, 0.08f, 0.08f), new Vector3(-w / 2 + 1.5f, 1.7f, -d / 2 + 0.04f), ThemeFactory.Cream));
            // Bunting
            for (int i = 0; i < 9; i++)
            {
                var s = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.09f, Height = 0.18f }, MaterialOverride = Mat(i % 2 == 0 ? season : ThemeFactory.Lavender) };
                s.Position = new Vector3(-w / 2 + 0.8f + i * (w - 1.6f) / 8f, 2.45f - Math.Abs(i - 4) * -0.04f, -d / 2 + 0.12f);
                _roomRoot.AddChild(s);
            }
            // Curtains framing the window
            _roomRoot.AddChild(Box(new Vector3(0.3f, 1.55f, 0.09f), new Vector3(-w / 2 + 0.55f, 1.72f, -d / 2 + 0.07f), ThemeFactory.Peach));
            _roomRoot.AddChild(Box(new Vector3(0.3f, 1.55f, 0.09f), new Vector3(-w / 2 + 2.45f, 1.72f, -d / 2 + 0.07f), ThemeFactory.Peach));
            // Wall clock
            var clock = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.29f, BottomRadius = 0.29f, Height = 0.06f }, MaterialOverride = Mat(ThemeFactory.Cream), Position = new Vector3(w / 2 - 1.05f, 2.18f, -d / 2 + 0.1f) };
            clock.Rotation = new Vector3(Mathf.Pi / 2f, 0, 0);
            _roomRoot.AddChild(clock);
            _roomRoot.AddChild(Box(new Vector3(0.035f, 0.2f, 0.03f), new Vector3(w / 2 - 1.05f, 2.26f, -d / 2 + 0.15f), ThemeFactory.Night));
            var hand2 = Box(new Vector3(0.035f, 0.15f, 0.03f), new Vector3(w / 2 - 0.98f, 2.13f, -d / 2 + 0.15f), ThemeFactory.Night);
            hand2.Rotation = new Vector3(0, 0, -1.1f);
            _roomRoot.AddChild(hand2);
            // Framed fish print + mint print
            _roomRoot.AddChild(Box(new Vector3(0.62f, 0.78f, 0.05f), new Vector3(-0.85f, 1.95f, -d / 2 + 0.05f), new Color("#8A5A3B")));
            _roomRoot.AddChild(Box(new Vector3(0.52f, 0.68f, 0.06f), new Vector3(-0.85f, 1.95f, -d / 2 + 0.06f), new Color("#FFE9B8")));
            // (abstract framed panels only — no loose fish models on the wall)
            _roomRoot.AddChild(Box(new Vector3(0.62f, 0.78f, 0.05f), new Vector3(0.0f, 1.9f, -d / 2 + 0.05f), new Color("#8A5A3B")));
            _roomRoot.AddChild(Box(new Vector3(0.52f, 0.68f, 0.06f), new Vector3(0.0f, 1.9f, -d / 2 + 0.06f), new Color("#B8F0C0")));
            // Corner floor lamp (fixed decor)
            var lamp = LoadModel("lamp_floor", 1.5, ThemeFactory.Peach);
            lamp.Position = new Vector3(w / 2 - 0.55f, 0, d / 2 - 0.55f);
            _roomRoot.AddChild(lamp);
            BuildKitchen(w, d);
            // Garden patch for house tier 3
            if (_svc.State.HouseTier >= 3)
            {
                _roomRoot.AddChild(Box(new Vector3(1.8f, 0.1f, 1.8f), new Vector3(w / 2 - 1.0f, 0.05f, d / 2 - 1.0f), new Color("#8FD694")));
                var tree = LoadModel("plant_tall", 1.6, new Color("#9ADBB5"));
                tree.Position = new Vector3(w / 2 - 1.0f, 0.1f, d / 2 - 1.0f);
                _roomRoot.AddChild(tree);
            }
        }

        private void BuildKitchen(float w, float d)
        {
            float backZ = -d / 2 + 0.62f;
            _counterCenter = new Vector3(0, 0, backZ);
            _counterHalf = new Vector2(2.0f, 0.6f);
            _staticObstacles.Clear();
            void StaticObs(float x, float z, float r) => _staticObstacles.Add((new Vector3(x, 0, z), r));

            var cabL = LoadModel("kitchen_cabinet", 0.82); ApplySolidColor(cabL, new Color("#9C7A5C"));
            cabL.Position = new Vector3(-1.35f, 0, backZ); _roomRoot.AddChild(cabL); StaticObs(-1.35f, backZ, 0.55f);
            var stove = LoadModel("kitchen_stove", 0.82); ApplySolidColor(stove, new Color("#8E8A99"));
            stove.Position = new Vector3(0, 0, backZ); _roomRoot.AddChild(stove); StaticObs(0, backZ, 0.55f);
            var sink = LoadModel("kitchen_sink", 0.82); ApplySolidColor(sink, new Color("#D8CDB8"));
            sink.Position = new Vector3(1.35f, 0, backZ); _roomRoot.AddChild(sink); StaticObs(1.35f, backZ, 0.55f);
            var fridge = LoadModel("kitchen_fridge", 1.85); ApplySolidColor(fridge, new Color("#A8D8C4"));
            fridge.Position = new Vector3(w / 2 - 0.75f, 0, backZ); _roomRoot.AddChild(fridge); StaticObs(w / 2 - 0.75f, backZ, 0.6f);
            // Avatar stands here — cats shouldn't walk through them either.
            StaticObs(0, -d / 2 + 1.64f, 0.42f);

            // Walnut countertop + tiled backsplash
            _roomRoot.AddChild(Box(new Vector3(3.3f, 0.07f, 0.85f), new Vector3(0, 0.845f, backZ), new Color("#7A5A44")));
            var tileCols = new[] { new Color("#9ADBB5"), new Color("#7FD6A4"), new Color("#B8F0C0"), new Color("#8FCBB8") };
            for (int i = 0; i < 8; i++)
                _roomRoot.AddChild(Box(new Vector3(0.38f, 0.34f, 0.05f), new Vector3(-1.4f + i * 0.4f, 1.02f, backZ - 0.44f), tileCols[i % 4]));
            // Runner rug in front of the counter
            _roomRoot.AddChild(Box(new Vector3(3.2f, 0.03f, 0.7f), new Vector3(0, 0.02f, backZ + 1.0f), new Color("#7FD6A4")));

            // Pot on the stove (steam originates here)
            var pot = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.17f, BottomRadius = 0.15f, Height = 0.2f }, MaterialOverride = Mat(new Color("#4A4458")), Position = new Vector3(0.18f, 0.98f, backZ + 0.05f) };
            _roomRoot.AddChild(pot);
            var lid = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.18f, BottomRadius = 0.18f, Height = 0.04f }, MaterialOverride = Mat(new Color("#6B6580")), Position = new Vector3(0.18f, 1.1f, backZ + 0.05f) };
            _roomRoot.AddChild(lid);
            var knob = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.045f, Height = 0.09f }, MaterialOverride = Mat(ThemeFactory.Peach), Position = new Vector3(0.18f, 1.15f, backZ + 0.05f) };
            _roomRoot.AddChild(knob);

            // Shelf with jars above the sink
            _roomRoot.AddChild(Box(new Vector3(1.5f, 0.06f, 0.3f), new Vector3(1.35f, 1.74f, backZ - 0.28f), new Color("#9C7A5C")));
            var jarCols = new[] { ThemeFactory.Peach, ThemeFactory.Lavender, ThemeFactory.Mint };
            for (int i = 0; i < 3; i++)
            {
                var jar = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.07f, Height = 0.19f }, MaterialOverride = Mat(jarCols[i]), Position = new Vector3(0.95f + i * 0.38f, 1.87f, backZ - 0.28f) };
                _roomRoot.AddChild(jar);
            }
            // Hanging utensils on a rail
            var rail = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.02f, Height = 0.95f }, MaterialOverride = Mat(new Color("#4A4458")), Position = new Vector3(0.62f, 1.32f, backZ - 0.36f) };
            rail.Rotation = new Vector3(0, 0, Mathf.Pi / 2f);
            _roomRoot.AddChild(rail);
            for (int i = 0; i < 3; i++)
                _roomRoot.AddChild(Box(new Vector3(0.045f, 0.3f, 0.03f), new Vector3(0.35f + i * 0.27f, 1.16f, backZ - 0.34f), new Color("#C9A876")));

            // Fruit bowl on the counter
            var fbowl = LoadModel("bowl", 0.15); fbowl.Position = new Vector3(-1.45f, 0.88f, backZ + 0.22f); _roomRoot.AddChild(fbowl);
            var fruitCols = new[] { new Color("#E86A5A"), new Color("#FFB88C"), new Color("#A8D8A8") };
            for (int i = 0; i < 3; i++)
            {
                var fr = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.055f, Height = 0.11f }, MaterialOverride = Mat(fruitCols[i]), Position = new Vector3(-1.52f + i * 0.09f, 0.97f, backZ + 0.22f + (i % 2) * 0.05f) };
                _roomRoot.AddChild(fr);
            }

            // Stove burners + oven handle so the stove reads as a stove from above
            foreach (var (bx, bz) in new[] { (-0.19f, -0.18f), (0.19f, -0.18f), (-0.19f, 0.18f), (0.19f, 0.18f) })
            {
                var burner = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.085f, BottomRadius = 0.085f, Height = 0.02f }, MaterialOverride = Mat(new Color("#241E2E")), Position = new Vector3(bx, 0.885f, backZ + bz) };
                _roomRoot.AddChild(burner);
            }
            _roomRoot.AddChild(Box(new Vector3(0.72f, 0.05f, 0.05f), new Vector3(0, 0.66f, backZ + 0.46f), new Color("#C9CDD6")));
            // Inset sink: steel rim + dark basin + faucet over the right cabinet
            _roomRoot.AddChild(Box(new Vector3(0.84f, 0.035f, 0.56f), new Vector3(1.35f, 0.885f, backZ + 0.05f), new Color("#C9CDD6")));
            _roomRoot.AddChild(Box(new Vector3(0.68f, 0.04f, 0.42f), new Vector3(1.35f, 0.89f, backZ + 0.05f), new Color("#5A6B73")));
            var faucetUp = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.035f, Height = 0.26f }, MaterialOverride = Mat(new Color("#C9CDD6")), Position = new Vector3(1.35f, 1.01f, backZ - 0.22f) };
            _roomRoot.AddChild(faucetUp);
            var faucetArm = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.025f, Height = 0.3f }, MaterialOverride = Mat(new Color("#C9CDD6")), Position = new Vector3(1.35f, 1.13f, backZ - 0.08f) };
            faucetArm.Rotation = new Vector3(Mathf.Pi / 2f, 0, 0);
            _roomRoot.AddChild(faucetArm);

            if (_svc.State.KitchenTier >= 2)
            {
                var micro = LoadModel("kitchen_microwave", 0.42); ApplySolidColor(micro, ThemeFactory.Cream);
                micro.Position = new Vector3(-1.35f, 0.9f, backZ); _roomRoot.AddChild(micro);
            }
            if (_svc.State.KitchenTier >= 3)
            {
                var cake = LoadModel("cake", 0.34); cake.Position = new Vector3(1.5f, 0.88f, backZ); _roomRoot.AddChild(cake);
            }
            // Serving bowls + fish by the counter
            for (int i = 0; i < 2; i++)
            {
                var bowl = LoadModel("bowl", 0.16);
                bowl.Position = new Vector3(-0.85f + i * 1.7f, 0, backZ + 1.15f);
                bowl.Name = "Bowl" + i;
                _roomRoot.AddChild(bowl);
            }
            var fish = LoadModel("fish", 0.2, ThemeFactory.Peach);
            fish.Position = new Vector3(-0.85f, 0.09f, backZ + 1.15f); // served in the left bowl
            fish.Rotation = new Vector3(0, 0.6f, 0);
            _roomRoot.AddChild(fish);
        }

        private Node3D MakeKnife()
        {
            var g = new Node3D();
            var blade = Box(new Vector3(0.035f, 0.3f, 0.09f), new Vector3(0, -0.2f, 0), new Color("#E8E4DA"));
            var edge = Box(new Vector3(0.04f, 0.3f, 0.02f), new Vector3(0, -0.2f, 0.05f), new Color("#B9B3C7"));
            var handle = Box(new Vector3(0.055f, 0.14f, 0.06f), new Vector3(0, -0.02f, 0), new Color("#8A5A3B"));
            g.AddChild(blade); g.AddChild(edge); g.AddChild(handle);
            return g;
        }

        private Node3D MakeSpoon()
        {
            var g = new Node3D();
            var shaft = Box(new Vector3(0.03f, 0.26f, 0.03f), new Vector3(0, -0.18f, 0), new Color("#C9A876"));
            var cup = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.045f, Height = 0.09f }, MaterialOverride = Mat(new Color("#C9A876")), Position = new Vector3(0, -0.33f, 0) };
            cup.Scale = new Vector3(1, 0.5f, 1.4f);
            g.AddChild(shaft); g.AddChild(cup);
            return g;
        }

        private static Skeleton3D FindSkeleton(Node n)
        {
            if (n is Skeleton3D sk) return sk;
            foreach (var c in n.GetChildren()) { var r = FindSkeleton(c); if (r != null) return r; }
            return null;
        }

        /// <summary>Attach knife+spoon to the character's right-hand bone so they move with the arm.</summary>
        private void AttachTools(Node3D modelRoot)
        {
            var knife = MakeKnife(); var spoon = MakeSpoon();
            _knives.Add(knife); _spoons.Add(spoon);
            var sk = FindSkeleton(modelRoot);
            string bone = null;
            if (sk != null)
            {
                for (int i = 0; i < sk.GetBoneCount(); i++)
                {
                    string bn = sk.GetBoneName(i).ToString().ToLowerInvariant().Replace("_", "").Replace(" ", "");
                    if (bn == "righthand" || bn == "rightwrist" || bn == "handr") { bone = sk.GetBoneName(i); break; }
                    if (bone == null && bn.Contains("righthand")) bone = sk.GetBoneName(i);
                }
            }
            if (sk != null && bone != null)
            {
                foreach (var tool in new[] { knife, spoon })
                {
                    var att = new BoneAttachment3D();
                    att.BoneName = bone;
                    att.BoneIdx = sk.FindBone(bone);
                    // Hand bone frame: offset the grip into the fist, blade pointing along -Y of the tool.
                    tool.Position = new Vector3(0, -0.03f, 0.01f);
                    tool.Rotation = new Vector3(-0.5f, 0, 0.15f);
                    att.AddChild(tool);
                    sk.AddChild(att);
                }
            }
            else
            {
                // Fallback: float at the old hand-ish spot (visible placeholder if rig changes).
                knife.Position = new Vector3(0.34f, 1.0f, 0.34f);
                spoon.Position = knife.Position;
                spoon.Rotation = knife.Rotation;
                modelRoot.AddChild(knife); modelRoot.AddChild(spoon);
            }
        }

        private void BuildAvatar()
        {
            _avatar = new Node3D { Name = "Avatar" };
            _avatarIdleModel = LoadModel("avatar", 1.55);
            _avatarIdleAnim = FindAnim(_avatarIdleModel);
            _avatar.AddChild(_avatarIdleModel);
            AttachTools(_avatarIdleModel);
            _avatarAttackModel = LoadModel("avatar_attack", 1.55);
            _avatarAttackAnim = FindAnim(_avatarAttackModel);
            _avatarAttackModel.Visible = false;
            _avatar.AddChild(_avatarAttackModel);
            AttachTools(_avatarAttackModel);
            int grid = _svc.GridSize;
            float d = grid * Cell;
            _avatar.Position = new Vector3(0, 0, -d / 2 + 1.64f); // at the counter, clear of it when leaning/lunging
            AddChild(_avatar);
            PlayAvatarClip();
        }

        private void PlayAvatarClip()
        {
            bool attack = _avatarMode == AvatarAnimMode.Chop;
            if (_avatarIdleModel != null) _avatarIdleModel.Visible = !attack;
            if (_avatarAttackModel != null) _avatarAttackModel.Visible = attack;
            var player = attack ? _avatarAttackAnim : _avatarIdleAnim;
            if (player == null) return;
            string wanted = attack ? "attack" : "idle";
            foreach (var a in player.GetAnimationList())
            {
                if (a.ToString().ToLowerInvariant().Contains(wanted))
                {
                    if (!player.IsPlaying() || player.CurrentAnimation != a) player.Play(a);
                    return;
                }
            }
        }

        private void BuildParticles()
        {
            _steam = new GpuParticles3D { Amount = 14, Lifetime = 1.6f, Position = new Vector3(0, 1.05f, 0) };
            _steam.Name = "Steam";
            var sm = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere, EmissionSphereRadius = 0.22f,
                Direction = new Vector3(0, 1, 0), Spread = 18, InitialVelocityMin = 0.3f, InitialVelocityMax = 0.55f,
                Gravity = Vector3.Zero, ScaleMin = 0.6f, ScaleMax = 1.3f
            };
            _steam.ProcessMaterial = sm;
            var smesh = new SphereMesh { Radius = 0.07f, Height = 0.14f,
                Material = new StandardMaterial3D { AlbedoColor = new Color(1, 1, 1, 0.4f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } };
            _steam.DrawPass1 = smesh;
            _steam.Emitting = false;
            AddChild(_steam);
            _sparkles = new GpuParticles3D { Amount = 36, Lifetime = 1.2f, OneShot = true, Explosiveness = 0.9f, Position = new Vector3(0, 1.4f, 0) };
            var pm = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere, EmissionSphereRadius = 0.4f,
                Direction = new Vector3(0, 1, 0), Spread = 55, InitialVelocityMin = 1.2f, InitialVelocityMax = 2.4f,
                Gravity = new Vector3(0, -1.6f, 0), ScaleMin = 0.7f, ScaleMax = 1.4f
            };
            _sparkles.ProcessMaterial = pm;
            _sparkles.DrawPass1 = new BoxMesh { Size = new Vector3(0.07f, 0.07f, 0.07f),
                Material = new StandardMaterial3D { AlbedoColor = ThemeFactory.Peach, EmissionEnabled = true, Emission = ThemeFactory.Peach, EmissionEnergyMultiplier = 2 } };
            _sparkles.Emitting = false;
            AddChild(_sparkles);
        }

        public void BurstSparkles() { _sparkles?.Restart(); }
        public void SetSteam(bool on) { if (_steam != null) _steam.Emitting = on; }

        // ---- state sync -----------------------------------------------------------
        public void RefreshFromState()
        {
            if (_svc == null) return;
            int grid = _svc.GridSize;
            string wall = _svc.State.WallpaperId, floor = _svc.State.FloorId, outfit = _svc.State.AvatarOutfit;
            if (grid != _lastGrid || wall != _lastWall || floor != _lastFloor || _svc.State.KitchenTier != _lastTier || _svc.State.HouseTier != _lastTier)
            {
                _lastGrid = grid; _lastWall = wall; _lastFloor = floor; _lastTier = _svc.State.KitchenTier * 10 + _svc.State.HouseTier;
                if (!_userZoomed) _dist = Mathf.Clamp(grid * Cell * 2.05f, 11f, 17f);
                BuildRoom();
                if (_avatar != null) _avatar.Position = new Vector3(0, 0, -grid * Cell / 2 + 1.64f);
                RepositionSteam();
            }
            RebuildPlaced();
            SyncCats();
            if (outfit != _lastOutfit)
            {
                _lastOutfit = outfit;
                var tintHex = _svc.Data.Item(outfit)?.Tint ?? "#FFFFFF";
                var tint = ThemeFactory.Hex(tintHex, Colors.White).Lerp(Colors.White, 0.45f);
                ApplyTint(_avatar, tint);
            }
        }

        private void RepositionSteam()
        {
            if (_steam == null) return;
            float d = _svc.GridSize * Cell;
            _steam.Position = new Vector3(0.18f, 1.18f, -d / 2 + 0.67f);
            _sparkles.Position = new Vector3(0, 1.5f, -d / 2 + 1.6f);
        }

        private Vector3 GridToWorld(int gx, int gz, ItemDef item, int rot)
        {
            float d = _svc.GridSize * Cell;
            var (wCells, dCells) = GameService.Footprint(item, rot);
            float x = -d / 2 + (gx + wCells / 2f) * Cell;
            float z = -d / 2 + (gz + dCells / 2f) * Cell;
            return new Vector3(x, 0, z);
        }

        private void RebuildPlaced()
        {
            foreach (var c in _placedRoot.GetChildren()) c.QueueFree();
            _placedObstacles.Clear();
            for (int i = 0; i < _svc.State.PlacedItems.Count; i++)
            {
                var p = _svc.State.PlacedItems[i];
                var item = _svc.Data.Item(p.ItemId);
                if (item == null) continue;
                var (wc, dc) = GameService.Footprint(item, p.RotationSteps);
                var node = LoadModel(item.Mesh, item.TargetHeight,
                    string.IsNullOrEmpty(item.Tint) ? null : ThemeFactory.Hex(item.Tint, Colors.White),
                    new Vector2(wc * Cell, dc * Cell), i);
                if (!string.IsNullOrEmpty(item.SolidColor))
                    ApplySolidColor(node, ThemeFactory.Hex(item.SolidColor, Colors.White));
                node.Name = "Placed_" + i;
                node.Position = GridToWorld(p.GridX, p.GridZ, item, p.RotationSteps);
                node.Rotation = new Vector3(0, -p.RotationSteps * Mathf.Pi / 2f, 0);
                _placedRoot.AddChild(node);
                float r = Mathf.Max(wc, dc) * Cell * 0.42f;
                _placedObstacles.Add((node.Position, r));
            }
        }

        private void SyncCats()
        {
            var seen = new HashSet<string>();
            foreach (var cat in _svc.State.Cats)
            {
                seen.Add(cat.InstanceId);
                if (_cats.ContainsKey(cat.InstanceId)) continue;
                var def = _svc.Data.Cat(cat.TypeId);
                string meshKey = def?.Mesh ?? "cat";
                double scaleMul = def?.Scale ?? 1.0;
                var actor = new CatActor
                {
                    InstanceId = cat.InstanceId, Personality = cat.Personality,
                    Phase = (float)(_rng.NextDouble() * 10)
                };
                var model = LoadModel(meshKey, 0.54 * scaleMul,
                    def == null ? null : (cat.TypeId == "liya" ? new Color(2.1f, 2.1f, 2.15f) : Colors.White.Lerp(ThemeFactory.Hex(def.Tint, Colors.White), 0.85f)));
                actor.AddChild(model);
                AddCatAccessories(actor, cat.TypeId, def, (float)scaleMul);
                actor.Anim = FindAnim(model);
                actor.Position = new Vector3(1.6f, 0, 1.25f); // deterministic visible welcome spot, then wanders
                _catRoot.AddChild(actor);
                _cats[cat.InstanceId] = actor;
                if (_catMode != WorldCatMode.Wander) AssignCatTarget(actor);
            }
            var toRemove = new List<string>();
            foreach (var id in _cats.Keys) if (!seen.Contains(id)) toRemove.Add(id);
            foreach (var id in toRemove) { _cats[id].QueueFree(); _cats.Remove(id); }
        }

        private static MeshInstance3D Ball(float r, Color c, Vector3 pos, Vector3 scale, Vector3 rot = default, bool emissive = false)
        {
            var mat = new StandardMaterial3D { AlbedoColor = c, Roughness = 0.9f };
            if (emissive) { mat.EmissionEnabled = true; mat.Emission = c; mat.EmissionEnergyMultiplier = 1.6f; }
            var mi = new MeshInstance3D { Mesh = new SphereMesh { Radius = r, Height = r * 2 }, MaterialOverride = mat, Position = pos };
            mi.Scale = scale; mi.Rotation = rot;
            return mi;
        }

        private static void AddCollar(CatActor a, Color c, float s, float outerR)
        {
            var collar = new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = 0.088f * s, OuterRadius = outerR * s, Rings = 20, RingSegments = 10 },
                MaterialOverride = Mat(c), Position = new Vector3(0, 0.305f * s, 0.045f * s)
            };
            a.AddChild(collar);
            // little bell at the front
            a.AddChild(Ball(0.032f * s, new Color("#E8C86A"), new Vector3(0, 0.27f * s, 0.17f * s), Vector3.One));
        }

        /// <summary>
        /// Per-type markings so cats are distinguishable despite sharing meshes:
        /// Liya = white with a black neck ring + black cap between her ears.
        /// </summary>
        private void AddCatAccessories(CatActor a, string typeId, CatTypeDef def, float s)
        {
            var dark = ThemeFactory.Hex(def?.Tint ?? "#7B5EA7", ThemeFactory.RoyalPurple).Darkened(0.45f);
            switch (typeId)
            {
                case "liya":
                    AddCollar(a, new Color("#241E2E"), s, 0.175f);
                    // Black cap over the top/back of the head — sits between the ears, tips stay clear.
                    a.AddChild(Ball(0.145f * s, new Color("#241E2E"), new Vector3(0, 0.462f * s, -0.035f * s), new Vector3(1.06f, 0.62f, 1.06f)));
                    break;
                case "maple": // royal top hat
                    AddCollar(a, new Color("#7B5EA7"), s, 0.155f);
                    var brim = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.14f * s, BottomRadius = 0.14f * s, Height = 0.018f }, MaterialOverride = Mat(new Color("#2A2438")), Position = new Vector3(0.075f * s, 0.5f * s, 0), Rotation = new Vector3(0, 0, 0.16f) };
                    var top = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.085f * s, BottomRadius = 0.09f * s, Height = 0.15f }, MaterialOverride = Mat(new Color("#2A2438")), Position = new Vector3(0.085f * s, 0.575f * s, 0), Rotation = new Vector3(0, 0, 0.16f) };
                    a.AddChild(brim); a.AddChild(top);
                    break;
                case "sorbet": // pink bow tie
                    AddCollar(a, new Color("#F2B8D8"), s, 0.155f);
                    var bowL = Box(new Vector3(0.09f * s, 0.05f * s, 0.03f), new Vector3(-0.055f * s, 0.3f * s, 0.18f * s), new Color("#E86AA8"));
                    bowL.Rotation = new Vector3(0, 0, 0.45f);
                    var bowR = Box(new Vector3(0.09f * s, 0.05f * s, 0.03f), new Vector3(0.055f * s, 0.3f * s, 0.18f * s), new Color("#E86AA8"));
                    bowR.Rotation = new Vector3(0, 0, -0.45f);
                    a.AddChild(bowL); a.AddChild(bowR);
                    break;
                case "comet": // golden forehead star
                    AddCollar(a, new Color("#FFB88C"), s, 0.155f);
                    a.AddChild(Ball(0.042f * s, new Color("#FFD98C"), new Vector3(0, 0.5f * s, 0.13f * s), new Vector3(1, 1, 0.5f), emissive: true));
                    break;
                case "nebula": // lavender gem
                    AddCollar(a, new Color("#3B2A5C"), s, 0.155f);
                    a.AddChild(Ball(0.034f * s, new Color("#C9B8E8"), new Vector3(0, 0.485f * s, 0.14f * s), new Vector3(1, 1, 0.5f), emissive: true));
                    break;
                case "wasabi": // leaf on head
                    AddCollar(a, new Color("#7FD6A4"), s, 0.155f);
                    a.AddChild(Ball(0.08f * s, new Color("#5FA86A"), new Vector3(0.06f * s, 0.545f * s, 0), new Vector3(1.5f, 0.28f, 0.7f), new Vector3(0, 0, 0.45f)));
                    break;
                case "mochi": // grey back spot
                    AddCollar(a, new Color("#B9B3C7"), s, 0.155f);
                    a.AddChild(Ball(0.095f * s, new Color("#B9B3C7"), new Vector3(0.03f * s, 0.365f * s, -0.09f * s), new Vector3(1.25f, 0.35f, 1.25f)));
                    break;
                case "pudding": // ginger back spot
                    AddCollar(a, new Color("#E8A06A"), s, 0.155f);
                    a.AddChild(Ball(0.09f * s, new Color("#E8A06A"), new Vector3(-0.03f * s, 0.36f * s, -0.1f * s), new Vector3(1.3f, 0.35f, 1.1f)));
                    break;
                default:
                    AddCollar(a, dark, s, 0.155f);
                    break;
            }
        }

        private static AnimationPlayer FindAnim(Node n)
        {
            if (n is AnimationPlayer ap) return ap;
            foreach (var c in n.GetChildren()) { var r = FindAnim(c); if (r != null) return r; }
            return null;
        }

        private Vector3 RandomRoomPoint()
        {
            float w = _svc.GridSize * Cell, d = w;
            return new Vector3((float)(_rng.NextDouble() * 2 - 1) * (w / 2 - 0.6f), 0,
                (float)(_rng.NextDouble() * 2 - 1) * (d / 2 - 0.6f) * 0.7f + d * 0.05f);
        }

        private void AssignCatTarget(CatActor a)
        {
            float d = _svc.GridSize * Cell;
            float backZ = -d / 2;
            switch (_catMode)
            {
                case WorldCatMode.Waiting:
                    int idx = new List<CatActor>(_cats.Values).IndexOf(a);
                    a.Target = new Vector3(-0.7f + idx * 1.1f, 0, backZ + 1.95f + (idx % 2) * 0.3f);
                    break;
                case WorldCatMode.Eating:
                    a.Target = new Vector3(a.InstanceId.GetHashCode() % 2 == 0 ? -0.85f : 0.85f, 0, backZ + 1.75f);
                    break;
                default:
                    a.Target = a.Personality == "Foodie"
                        ? new Vector3((float)(_rng.NextDouble() * 2 - 1) * 1.6f, 0, backZ + 1.6f + (float)_rng.NextDouble() * 1.2f)
                        : RandomRoomPoint();
                    break;
            }
            a.HasTarget = true;
        }

        public void SetCatMode(WorldCatMode mode)
        {
            _catMode = mode;
            foreach (var a in _cats.Values) { AssignCatTarget(a); a.WaitTimer = 0; }
        }

        public void SetAvatarMode(AvatarAnimMode mode)
        {
            _avatarMode = mode;
            PlayAvatarClip();
            SetSteam(mode == AvatarAnimMode.Chop || mode == AvatarAnimMode.Stir || mode == AvatarAnimMode.Plate);
        }

        // ---- edit mode ghost -------------------------------------------------------
        public void SetGhost(string meshKey, ItemDef item, int gx, int gz, int rot, bool valid)
        {
            ClearGhost();
            if (item == null) return;
            var (wc, dc) = GameService.Footprint(item, rot);
            _ghost = LoadModel(meshKey, item.TargetHeight, valid ? ThemeFactory.LightGreen : ThemeFactory.Danger,
                new Vector2(wc * Cell, dc * Cell), -1);
            _ghost.Position = GridToWorld(gx, gz, item, rot);
            _ghost.Rotation = new Vector3(0, -rot * Mathf.Pi / 2f, 0);
            AddChild(_ghost);
        }

        public void ClearGhost() { _ghost?.QueueFree(); _ghost = null; }

        // ---- per-frame presentation ---------------------------------------------------
        private void UpdateCamera()
        {
            if (_cam == null) return;
            var look = new Vector3(0, 0.55f, -0.6f);
            var off = new Vector3(Mathf.Sin(_yaw) * Mathf.Cos(_pitch), Mathf.Sin(_pitch), Mathf.Cos(_yaw) * Mathf.Cos(_pitch)) * _dist;
            _cam.GlobalPosition = look + off;
            _cam.LookAt(look);
        }

        public override void _Process(double delta)
        {
            _t += (float)delta;
            AnimateAvatar();
            AnimateCats((float)delta);
            if (_sparkles != null && _sparkles.Emitting == false && _catMode == WorldCatMode.Eating) { /* one-shot handles itself */ }
        }

        private void AnimateAvatar()
        {
            if (_avatar == null) return;
            float amp = ReducedMotion ? 0.25f : 1f;
            var basePos = _avatar.Position;
            float bob = Mathf.Sin(_t * 2.2f) * 0.02f * amp;
            float lean = 0.05f, sway = 0f;
            // Idle/happy face the camera (model front = +Z at yaw 0); cooking faces the stove (-Z).
            float baseYaw = (_avatarMode == AvatarAnimMode.Chop || _avatarMode == AvatarAnimMode.Stir
                || _avatarMode == AvatarAnimMode.Plate || _avatarMode == AvatarAnimMode.Sad) ? Mathf.Pi : 0f;
            switch (_avatarMode)
            {
                case AvatarAnimMode.Chop:
                    lean = 0.09f; bob = Mathf.Abs(Mathf.Sin(_t * 7f)) * -0.03f * amp; break;
                case AvatarAnimMode.Stir:
                    lean = 0.08f; sway = Mathf.Sin(_t * 3.2f) * 0.16f * amp; break;
                case AvatarAnimMode.Plate:
                    lean = 0.06f; sway = Mathf.Sin(_t * 1.8f) * 0.08f * amp; break;
                case AvatarAnimMode.Happy:
                    bob = Mathf.Abs(Mathf.Sin(_t * 5f)) * 0.16f * amp; lean = -0.05f;
                    sway = Mathf.Sin(_t * 2.5f) * 0.45f * amp; break;
                case AvatarAnimMode.Sad:
                    lean = 0.3f; bob = -0.04f; amp = 0.3f; break;
            }
            _avatar.Rotation = new Vector3(lean, baseYaw + sway, 0);
            _avatar.Position = new Vector3(basePos.X, bob, basePos.Z);
            if (_avatarIdleAnim != null && !_avatarIdleAnim.IsPlaying()) PlayAvatarClip();
            bool showKnife = _avatarMode == AvatarAnimMode.Chop;
            bool showSpoon = _avatarMode == AvatarAnimMode.Stir;
            foreach (var k in _knives) k.Visible = showKnife;
            foreach (var s in _spoons) s.Visible = showSpoon;
        }

        private void AnimateCats(float delta)
        {
            foreach (var a in _cats.Values)
            {
                if (!a.HasTarget) AssignCatTarget(a);
                var to = a.Target - a.Position; to.Y = 0;
                float dist = to.Length();
                bool arrived = dist < 0.12f;
                if (a.WaitTimer > 0)
                {
                    a.WaitTimer -= delta;
                    a.PlayAnim(_catMode == WorldCatMode.Eating ? "eat" : "idle");
                    if (_catMode == WorldCatMode.Eating)
                        a.Rotation = new Vector3(Mathf.Abs(Mathf.Sin(_t * 5f + a.Phase)) * 0.16f, a.Rotation.Y, 0);
                    else
                        a.Rotation = new Vector3(0, a.Rotation.Y, 0);
                    if (a.WaitTimer <= 0 && _catMode == WorldCatMode.Wander) AssignCatTarget(a);
                    continue;
                }
                if (arrived)
                {
                    a.Rotation = new Vector3(0, a.Rotation.Y, 0);
                    a.PlayAnim(_catMode == WorldCatMode.Eating ? "eat" : "idle");
                    if (_catMode == WorldCatMode.Eating && a.Personality != "Sleepy")
                        a.Rotation = new Vector3(Mathf.Abs(Mathf.Sin(_t * 5f + a.Phase)) * 0.16f, a.Rotation.Y, 0);
                    float wait = a.Personality == "Sleepy" ? 4f + (float)_rng.NextDouble() * 4f
                        : _catMode == WorldCatMode.Wander ? 1f + (float)_rng.NextDouble() * 3.5f : 2f;
                    a.WaitTimer = wait;
                    a.HasTarget = _catMode != WorldCatMode.Wander;
                    continue;
                }
                var dir = to.Normalized();
                a.Position += dir * a.Speed * delta;
                ResolveCatCollisions(a);
                float targetYaw = Mathf.Atan2(dir.X, dir.Z);
                a.Rotation = new Vector3(0, Mathf.LerpAngle(a.Rotation.Y, targetYaw, Math.Min(1f, delta * 6f)), 0);
                a.PlayAnim("walk");
            }
        }

        /// <summary>Keep cats out of furniture/counter/avatar: push-out circles + counter rect + room bounds.</summary>
        private void ResolveCatCollisions(CatActor a)
        {
            void PushCircle(Vector3 center, float r)
            {
                var dx = a.Position.X - center.X; var dz = a.Position.Z - center.Z;
                float min = r + 0.16f;
                float d2 = dx * dx + dz * dz;
                if (d2 < min * min && d2 > 0.0001f)
                {
                    float dist = Mathf.Sqrt(d2);
                    a.Position = new Vector3(center.X + dx / dist * min, 0, center.Z + dz / dist * min);
                }
            }
            foreach (var (pos, r) in _placedObstacles) PushCircle(pos, r);
            foreach (var (pos, r) in _staticObstacles) PushCircle(pos, r);
            // Counter block
            float hw = _counterHalf.X + 0.16f, hd = _counterHalf.Y + 0.16f;
            float relX = a.Position.X - _counterCenter.X, relZ = a.Position.Z - _counterCenter.Z;
            if (Mathf.Abs(relX) < hw && Mathf.Abs(relZ) < hd)
            {
                float pushX = hw - Mathf.Abs(relX), pushZ = hd - Mathf.Abs(relZ);
                a.Position = pushX < pushZ
                    ? new Vector3(_counterCenter.X + Mathf.Sign(relX == 0 ? 1 : relX) * hw, 0, a.Position.Z)
                    : new Vector3(a.Position.X, 0, _counterCenter.Z + Mathf.Sign(relZ == 0 ? 1 : relZ) * hd);
            }
            float half = _svc.GridSize * Cell / 2f - 0.35f;
            a.Position = new Vector3(Mathf.Clamp(a.Position.X, -half, half), 0,
                Mathf.Clamp(a.Position.Z, -half, half));
        }

        // ---- input: gentle orbit/zoom + tap-to-select in edit mode --------------------
        public override void _UnhandledInput(InputEvent ev)
        {
            if (ev is InputEventScreenTouch touch)
            {
                if (touch.Pressed) { _touches[touch.Index] = touch.Position; _touchActive = true; _touchStart = touch.Position; }
                else
                {
                    _touches.Remove(touch.Index);
                    if (_touches.Count == 0 && _touchActive)
                    {
                        _touchActive = false;
                        if (EditPickEnabled && touch.Position.DistanceTo(_touchStart) < 24f) TryPick(touch.Position);
                    }
                }
            }
            else if (ev is InputEventScreenDrag drag)
            {
                if (_touches.ContainsKey(drag.Index)) _touches[drag.Index] = drag.Position;
                if (_touches.Count == 2)
                {
                    var pts = new List<Vector2>(_touches.Values);
                    float now = pts[0].DistanceTo(pts[1]);
                    float prev = _lastPinch > 0 ? _lastPinch : now;
                    if (prev > 0) _dist = Mathf.Clamp(_dist * (prev / Math.Max(1f, now)), 6f, 19f); _userZoomed = true;
                    _lastPinch = now;
                    UpdateCamera();
                }
                else if (_touches.Count == 1)
                {
                    _yaw = Mathf.Clamp(_yaw - drag.Relative.X * 0.004f, -1.15f, 1.15f);
                    _pitch = Mathf.Clamp(_pitch + drag.Relative.Y * 0.003f, 0.34f, 1.2f);
                    UpdateCamera();
                }
            }
            else if (ev is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed)
            { _dist = Mathf.Clamp(_dist - 1f, 6f, 17f); _userZoomed = true; UpdateCamera(); }
            else if (ev is InputEventMouseButton mb2 && mb2.ButtonIndex == MouseButton.WheelDown && mb2.Pressed)
            { _dist = Mathf.Clamp(_dist + 1f, 6f, 17f); _userZoomed = true; UpdateCamera(); }
            else if (ev is InputEventMagnifyGesture mag)
            { _dist = Mathf.Clamp(_dist / (float)mag.Factor, 6f, 17f); _userZoomed = true; UpdateCamera(); }
            if (ev is InputEventScreenTouch st && !st.Pressed) _lastPinch = 0;
        }

        private float _lastPinch;

        private void TryPick(Vector2 screenPos)
        {
            var from = _cam.ProjectRayOrigin(screenPos);
            var dir = _cam.ProjectRayNormal(screenPos);
            var query = PhysicsRayQueryParameters3D.Create(from, from + dir * 60f);
            query.CollideWithAreas = false; query.CollideWithBodies = true;
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
            if (hit.TryGetValue("collider", out var col) && col.AsGodotObject() is Node colNode)
            {
                Node n = colNode;
                while (n != null)
                {
                    if (n.HasMeta("placed_index")) { PlacedPicked?.Invoke((int)n.GetMeta("placed_index")); return; }
                    n = n.GetParent();
                }
            }
        }
    }
}
