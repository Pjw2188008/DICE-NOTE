using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DiceNote
{
    public sealed class DiceTrayGraphic : MaskableGraphic
    {
        [Header("주사위 받침과 눈 색상")]
        [SerializeField] private Color rim = new Color32(123, 96, 64, 255);
        [SerializeField] private Color felt = new Color32(46, 94, 81, 255);
        [SerializeField] private Color dieFace = new Color32(255, 250, 233, 255);
        [SerializeField] private Color dots = new Color32(33, 47, 49, 255);
        [SerializeField] private Color oneDot = new Color32(156, 48, 47, 255);

        private static readonly Quaternion View = Quaternion.Inverse(Quaternion.Euler(59f, -12f, 0f));
        private static readonly DicePose[] Preview =
        {
            new DicePose(new Vector3(-1.0f, 0.37f, 0.35f), Quaternion.Euler(90f, 18f, 0f)),
            new DicePose(new Vector3(1.0f, 0.37f, 0.35f), Quaternion.Euler(0f, -19f, 0f))
        };
        private readonly List<VisibleFace> visibleFaces = new List<VisibleFace>();
        private DicePose[] shown;
        private DicePose[] target;

        private struct VisibleFace
        {
            public int Value;
            public Vector3 Normal, Center, Right, Up;
            public float Depth;
        }

        internal void Show(DicePose[] poses, bool smooth)
        {
            if (shown == null || shown.Length != poses.Length)
            {
                shown = new DicePose[poses.Length];
                target = new DicePose[poses.Length];
                Array.Copy(poses, shown, poses.Length);
            }
            Array.Copy(poses, target, poses.Length);
            if (!smooth)
                Array.Copy(poses, shown, poses.Length);
            SetVerticesDirty();
        }

        private void Update()
        {
            if (shown == null)
                return;
            float blend = 1f - Mathf.Exp(-28f * Time.unscaledDeltaTime);
            bool changed = false;
            for (int i = 0; i < shown.Length; i++)
            {
                if ((shown[i].Position - target[i].Position).sqrMagnitude < 0.00001f &&
                    Quaternion.Angle(shown[i].Rotation, target[i].Rotation) < 0.3f)
                    continue;
                shown[i] = new DicePose(Vector3.Lerp(shown[i].Position, target[i].Position, blend),
                    Quaternion.Slerp(shown[i].Rotation, target[i].Rotation, blend));
                changed = true;
            }
            if (changed)
                SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect area = GetPixelAdjustedRect();
            Rectangle(mesh, area, rim);
            Rectangle(mesh, Rect.MinMaxRect(area.xMin + 6, area.yMin + 6, area.xMax - 6, area.yMax - 6), felt);
            DicePose[] poses = shown ?? (Application.isPlaying ? null : Preview);
            if (poses == null)
                return;

            visibleFaces.Clear();
            foreach (DicePose pose in poses)
            {
                for (int value = 1; value <= 6; value++)
                {
                    Vector3 local = DiceRoller.Normal(value);
                    Vector3 normal = pose.Rotation * local;
                    if ((View * normal).z >= -0.001f)
                        continue;
                    Vector3 reference = Mathf.Abs(local.y) > 0.5f ? Vector3.forward : Vector3.up;
                    Vector3 right = Vector3.Cross(reference, local);
                    Vector3 center = pose.Position + normal * (DiceRoller.DieSize * 0.5f);
                    visibleFaces.Add(new VisibleFace
                    {
                        Value = value,
                        Normal = normal,
                        Center = center,
                        Right = pose.Rotation * right,
                        Up = pose.Rotation * Vector3.Cross(local, right),
                        Depth = (View * center).z
                    });
                }
            }
            visibleFaces.Sort((first, second) => second.Depth.CompareTo(first.Depth));
            float scale = Mathf.Min(area.width / 9.5f, area.height / 4.7f);
            foreach (VisibleFace face in visibleFaces)
                DrawFace(mesh, face, area.center, scale);
        }

        private void DrawFace(VertexHelper mesh, VisibleFace face, Vector2 origin, float scale)
        {
            Vector3 right = face.Right * (DiceRoller.DieSize * 0.5f);
            Vector3 up = face.Up * (DiceRoller.DieSize * 0.5f);
            float lighting = Vector3.Dot(face.Normal, new Vector3(-0.42f, 0.87f, -0.25f));
            Color tint = Color.Lerp(dieFace, dots, (1f - lighting) * 0.16f);
            Quad(mesh,
                Project(face.Center - right - up, origin, scale), Project(face.Center - right + up, origin, scale),
                Project(face.Center + right + up, origin, scale), Project(face.Center + right - up, origin, scale), tint);

            if (face.Value % 2 != 0)
                Pip(mesh, face, 0, 0, origin, scale);
            if (face.Value >= 2)
            {
                Pip(mesh, face, -1, 1, origin, scale);
                Pip(mesh, face, 1, -1, origin, scale);
            }
            if (face.Value >= 4)
            {
                Pip(mesh, face, 1, 1, origin, scale);
                Pip(mesh, face, -1, -1, origin, scale);
            }
            if (face.Value == 6)
            {
                Pip(mesh, face, -1, 0, origin, scale);
                Pip(mesh, face, 1, 0, origin, scale);
            }
        }

        private void Pip(VertexHelper mesh, VisibleFace face, int x, int y, Vector2 origin, float scale)
        {
            Vector3 center = face.Center + (face.Right * x + face.Up * y) * (DiceRoller.DieSize * 0.26f);
            Color color = face.Value == 1 ? oneDot : dots;
            float radius = DiceRoller.DieSize * (face.Value == 1 ? 0.114f : 0.083f);
            int start = mesh.currentVertCount;
            mesh.AddVert(Project(center, origin, scale), color, Vector2.zero);
            const int edges = 12;
            for (int i = 0; i < edges; i++)
            {
                float angle = i * Mathf.PI * 2f / edges;
                Vector3 offset = face.Right * Mathf.Cos(angle) + face.Up * Mathf.Sin(angle);
                mesh.AddVert(Project(center + offset * radius, origin, scale), color, Vector2.zero);
                mesh.AddTriangle(start, start + 1 + i, start + 1 + (i + 1) % edges);
            }
        }

        private static Vector2 Project(Vector3 position, Vector2 origin, float scale) =>
            origin + (Vector2)(View * (position - new Vector3(0, 0.52f, 0))) * scale;

        private static void Rectangle(VertexHelper mesh, Rect rect, Color tint) =>
            Quad(mesh, new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMin, rect.yMax),
                new Vector2(rect.xMax, rect.yMax), new Vector2(rect.xMax, rect.yMin), tint);

        private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color tint)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddVert(d, tint, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }
}
