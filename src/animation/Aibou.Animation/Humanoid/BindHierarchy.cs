using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Animation.Humanoid;

/// <summary>Bind frames in model space, independent of skin palette order.</summary>
internal sealed class BindHierarchy
{
    internal readonly int[] Order;
    internal readonly Transform[] Globals;

    internal BindHierarchy(AibouSkeleton skeleton)
    {
        SkeletonJoint[] joints = skeleton.Joints;
        Order = new int[joints.Length];
        Globals = new Transform[joints.Length];
        var visit = new byte[joints.Length];
        var path = new Stack<int>();
        int written = 0;
        for (int start = 0; start < joints.Length; start++)
        {
            int current = start;
            while (current != -1)
            {
                if ((uint)current >= (uint)joints.Length || visit[current] == 1)
                {
                    throw new ArgumentException($"Invalid or cyclic parent chain at joint {start}.", nameof(skeleton));
                }

                if (visit[current] == 2)
                {
                    break;
                }

                visit[current] = 1;
                path.Push(current);
                current = joints[current].ParentIndex;
            }

            while (path.TryPop(out int index))
            {
                Order[written++] = index;
                visit[index] = 2;
                Transform parent = Parent(joints[index].ParentIndex);
                Transform local = joints[index].RestLocalTransform;
                Globals[index] = new Transform(
                    parent.Position + Vector3.Transform(parent.Scale * local.Position, parent.Rotation),
                    SkeletonPose.NormalizeOrIdentity(parent.Rotation * SkeletonPose.NormalizeOrIdentity(local.Rotation)),
                    parent.Scale * local.Scale);
            }
        }
    }

    internal Transform Parent(int index) => index < 0 ? Transform.Identity : Globals[index];
}
