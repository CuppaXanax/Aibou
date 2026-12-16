using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Triangle mesh generated from 2D path geometry.</summary>
public sealed class DrawingMesh2D
{
    /// <summary>Creates a mesh from its vertex and index buffers.</summary>
    public DrawingMesh2D(Vector2[] vertices, int[] indices)
    {
        Vertices = vertices;
        Indices = indices;
    }
    /// <summary>Gets mesh vertices.</summary>
    public Vector2[] Vertices { get; }
    /// <summary>Gets triangle indices.</summary>
    public int[] Indices { get; }

    /// <summary>Returns a copy of the mesh transformed by a two-dimensional affine matrix.</summary>
    public DrawingMesh2D Transform(Matrix3x2 transform)
    {
        Vector2[] vertices = new Vector2[Vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] = Vector2.Transform(Vertices[i], transform);
        }

        return new DrawingMesh2D(vertices, (int[])Indices.Clone());
    }
}
