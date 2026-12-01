using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DiceNote
{
    [Serializable]
    internal struct DicePose
    {
        public Vector3 Position;
        public Quaternion Rotation;

        internal DicePose(Vector3 position, Quaternion rotation)
        {
            Position = position;
            Rotation = rotation;
        }
    }

    public sealed class DiceRoller : MonoBehaviour
    {
        [Header("주사위 물리와 표시")]
        [SerializeField] private Rigidbody diePrefab;
        [SerializeField] private PhysicsMaterial trayMaterial;
        [SerializeField] private DiceTrayGraphic trayDisplay;
        [SerializeField, Range(1f, 2.5f)] private float throwHeight = 1.6f;
        [SerializeField, Range(0.5f, 3f)] private float minimumRollTime = 1.2f;
        [SerializeField, Range(2f, 6f)] private float maximumRollTime = 3.2f;

        internal const float TrayWidth = 8.4f;
        internal const float TrayDepth = 3.6f;
        internal const float DieSize = 0.74f;
        private const float FixedStep = 1f / 60f;
        private static readonly Vector3[] FaceNormals =
            { Vector3.up, Vector3.right, Vector3.forward, Vector3.back, Vector3.left, Vector3.down };
        private Scene scene;
        private PhysicsScene simulation;
        private Rigidbody[] bodies;
        private DicePose[] poses;
        private float elapsed;
        private float accumulator;
        internal DicePose[] Poses => poses;

        internal bool Begin(int count)
        {
            if (diePrefab == null || trayDisplay == null)
                return false;
            if (!scene.IsValid())
                CreateTray();
            if (bodies == null || bodies.Length != count)
            {
                if (bodies != null)
                    foreach (Rigidbody die in bodies)
                    {
                        die.gameObject.SetActive(false);
                        Destroy(die.gameObject);
                    }
                bodies = new Rigidbody[count];
                for (int i = 0; i < count; i++)
                {
                    bodies[i] = Instantiate(diePrefab);
                    SceneManager.MoveGameObjectToScene(bodies[i].gameObject, scene);
                }
                poses = new DicePose[count];
            }

            elapsed = accumulator = 0;
            int perPlayer = count == 1 ? 1 : count / 2;
            float separation = Mathf.Min(2f, (TrayWidth - 1.6f) / perPlayer);
            for (int i = 0; i < bodies.Length; i++)
            {
                Rigidbody die = bodies[i];
                die.isKinematic = false;
                float x = (i % perPlayer - (perPlayer - 1) * 0.5f) * separation;
                int direction = i < perPlayer ? 1 : -1;
                die.position = new Vector3(x, throwHeight + (i % 2) * 0.16f, -0.80f * direction);
                die.rotation = UnityEngine.Random.rotationUniform;
                die.linearVelocity = new Vector3(UnityEngine.Random.Range(-0.85f, 0.85f), 0.45f,
                    UnityEngine.Random.Range(1.55f, 2.8f) * direction);
                die.angularVelocity = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(12f, 21f);
                die.WakeUp();
            }
            Capture(false);
            return true;
        }

        internal int[] Step(float delta)
        {
            accumulator += Mathf.Min(delta, 0.1f);
            while (accumulator >= FixedStep)
            {
                simulation.Simulate(FixedStep);
                accumulator -= FixedStep;
                elapsed += FixedStep;
            }
            bool settled = elapsed >= minimumRollTime;
            foreach (Rigidbody die in bodies)
                settled &= die.IsSleeping() || (die.linearVelocity.sqrMagnitude < 0.015f &&
                    die.angularVelocity.sqrMagnitude < 0.035f && Mathf.Abs(die.position.y - DieSize * 0.5f) < 0.055f);
            if (!settled && elapsed < Mathf.Max(minimumRollTime, maximumRollTime))
            {
                Capture(false);
                return null;
            }
            return Capture(true);
        }

        private int[] Capture(bool finish)
        {
            int[] values = finish ? new int[bodies.Length] : null;
            for (int i = 0; i < bodies.Length; i++)
            {
                Rigidbody die = bodies[i];
                Quaternion rotation = die.rotation;
                Vector3 position = die.position;
                if (finish)
                {
                    int face = TopFace(rotation);
                    values[i] = face;
                    Quaternion align = Quaternion.FromToRotation(rotation * Normal(face), Vector3.up);
                    rotation = align * rotation;
                    position.y = DieSize * 0.5f;
                    die.isKinematic = true;
                }
                poses[i] = new DicePose(position, rotation);
            }
            trayDisplay.Show(poses, !finish);
            return values;
        }

        internal void ShowRemote(DicePose[] received, bool rolling)
        {
            if (trayDisplay != null && received != null && received.Length > 0)
                trayDisplay.Show(received, rolling);
        }

        internal static Vector3 Normal(int face) => FaceNormals[face - 1];

        internal static int TopFace(Quaternion rotation)
        {
            int top = 1;
            float highest = float.NegativeInfinity;
            for (int face = 1; face <= FaceNormals.Length; face++)
            {
                float height = (rotation * Normal(face)).y;
                if (height > highest)
                {
                    top = face;
                    highest = height;
                }
            }
            return top;
        }

        private void CreateTray()
        {
            scene = SceneManager.CreateScene("DicePhysics-" + GetInstanceID(), new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            simulation = scene.GetPhysicsScene();
            AddBoundary("바닥", new Vector3(0, -0.14f, 0), new Vector3(TrayWidth, 0.28f, TrayDepth));
            for (int side = -1; side <= 1; side += 2)
            {
                AddBoundary("좌우 벽", new Vector3(side * (TrayWidth + 0.18f) * 0.5f, 1.8f, 0),
                    new Vector3(0.18f, 3.6f, TrayDepth + 0.36f));
                AddBoundary("앞뒤 벽", new Vector3(0, 1.8f, side * (TrayDepth + 0.18f) * 0.5f),
                    new Vector3(TrayWidth, 3.6f, 0.18f));
            }
        }

        private void AddBoundary(string label, Vector3 center, Vector3 size)
        {
            var boundary = new GameObject(label);
            SceneManager.MoveGameObjectToScene(boundary, scene);
            boundary.transform.position = center;
            var collider = boundary.AddComponent<BoxCollider>();
            collider.size = size;
            collider.sharedMaterial = trayMaterial;
        }

        private void OnDestroy()
        {
            if (scene.IsValid() && scene.isLoaded)
                SceneManager.UnloadSceneAsync(scene);
        }
    }
}
