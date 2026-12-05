using Silk.NET.Maths;
using Silk.NET.OpenGL;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace lab4
{
    internal class ObjectResourceReader
    {
        public static unsafe GlObject CreateObjectFromResource(GL Gl, string resourceName)
        {
            List<float[]> objVertices = new List<float[]>();
            List<float[]> objNormals = new List<float[]>();
            List<(int vIdx, int vnIdx)[]> objFaces = new List<(int, int)[]>();
            bool hasFaceNormals = false;

            string fullResourceName = "lab4.Resources." + resourceName;
            using (var objStream = typeof(ObjectResourceReader).Assembly.GetManifestResourceStream(fullResourceName))
            using (var objReader = new StreamReader(objStream!))
            {
                while (!objReader.EndOfStream)
                {
                    var line = objReader.ReadLine();

                    if (string.IsNullOrWhiteSpace(line))
                        continue;

                    int commentIdx = line.IndexOf('#');
                    if (commentIdx >= 0)
                        line = line.Substring(0, commentIdx);

                    var parts = line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 0)
                        continue;

                    var lineClassifier = parts[0];
                    var lineData = parts[1..];

                    switch (lineClassifier)
                    {
                        case "v":
                            float[] vertex = new float[3];
                            for (int i = 0; i < vertex.Length; ++i)
                                vertex[i] = float.Parse(lineData[i], CultureInfo.InvariantCulture);
                            objVertices.Add(vertex);
                            break;

                        case "vn":
                            var parsedNormal = new Vector3D<float>(
                                float.Parse(lineData[0], CultureInfo.InvariantCulture),
                                float.Parse(lineData[1], CultureInfo.InvariantCulture),
                                float.Parse(lineData[2], CultureInfo.InvariantCulture)
                            );
                            if (parsedNormal.LengthSquared > 0)
                                parsedNormal = Vector3D.Normalize(parsedNormal);
                            objNormals.Add(new[] { parsedNormal.X, parsedNormal.Y, parsedNormal.Z });
                            break;

                        case "f":
                            var faceVertices = new List<(int vIdx, int vnIdx)>();
                            for (int i = 0; i < lineData.Length; ++i)
                            {
                                var tokens = lineData[i].Split('/');
                                int rawV = int.Parse(tokens[0], CultureInfo.InvariantCulture);
                                int vIdx = rawV < 0 ? objVertices.Count + rawV : rawV - 1;

                                int vnIdx = -1;
                                if (tokens.Length >= 3 && !string.IsNullOrEmpty(tokens[2]))
                                {
                                    int rawVn = int.Parse(tokens[2], CultureInfo.InvariantCulture);
                                    vnIdx = rawVn < 0 ? objNormals.Count + rawVn : rawVn - 1;
                                    hasFaceNormals = true;
                                }

                                faceVertices.Add((vIdx, vnIdx));
                            }

                            for (int i = 1; i < faceVertices.Count - 1; ++i)
                                objFaces.Add(new[] { faceVertices[0], faceVertices[i], faceVertices[i + 1] });
                            break;

                        default:
                            break;
                    }
                }
            }

            List<float> glVertices = new List<float>();
            List<float> glColors = new List<float>();
            List<uint> glIndexArray = new List<uint>();

            if (hasFaceNormals)
            {
                var vertexMap = new Dictionary<(int vIdx, int vnIdx), uint>();
                uint nextIndex = 0;

                foreach (var objFace in objFaces)
                {
                    Vector3D<float>? fallbackNormal = null;

                    foreach (var (vIdx, vnIdx) in objFace)
                    {
                        if (vnIdx >= 0 && vnIdx < objNormals.Count)
                        {
                            if (!vertexMap.TryGetValue((vIdx, vnIdx), out uint glIdx))
                            {
                                var v = objVertices[vIdx];
                                var n = objNormals[vnIdx];
                                glVertices.Add(v[0]);
                                glVertices.Add(v[1]);
                                glVertices.Add(v[2]);
                                glVertices.Add(n[0]);
                                glVertices.Add(n[1]);
                                glVertices.Add(n[2]);
                                glColors.AddRange([1.0f, 0.0f, 0.0f, 1.0f]);

                                glIdx = nextIndex++;
                                vertexMap[(vIdx, vnIdx)] = glIdx;
                            }
                            glIndexArray.Add(glIdx);
                        }
                        else
                        {
                            if (fallbackNormal == null)
                            {
                                var va = objVertices[objFace[0].vIdx];
                                var vb = objVertices[objFace[1].vIdx];
                                var vc = objVertices[objFace[2].vIdx];
                                var a = new Vector3D<float>(va[0], va[1], va[2]);
                                var b = new Vector3D<float>(vb[0], vb[1], vb[2]);
                                var c = new Vector3D<float>(vc[0], vc[1], vc[2]);
                                var cross = Vector3D.Cross(b - a, c - a);
                                fallbackNormal = cross.LengthSquared > 0 ? Vector3D.Normalize(cross) : Vector3D<float>.UnitY;
                            }

                            var v = objVertices[vIdx];
                            var fn = fallbackNormal.Value;
                            glVertices.Add(v[0]);
                            glVertices.Add(v[1]);
                            glVertices.Add(v[2]);
                            glVertices.Add(fn.X);
                            glVertices.Add(fn.Y);
                            glVertices.Add(fn.Z);
                            glColors.AddRange([1.0f, 0.0f, 0.0f, 1.0f]);
                            glIndexArray.Add(nextIndex++);
                        }
                    }
                }
            }
            else
            {
                List<ObjVertexTransformationData> vertexTransformations = new List<ObjVertexTransformationData>();
                foreach (var objVertex in objVertices)
                {
                    vertexTransformations.Add(new ObjVertexTransformationData(
                        new Vector3D<float>(objVertex[0], objVertex[1], objVertex[2]),
                        Vector3D<float>.Zero,
                        0
                        ));
                }

                foreach (var objFace in objFaces)
                {
                    var a = vertexTransformations[objFace[0].vIdx];
                    var b = vertexTransformations[objFace[1].vIdx];
                    var c = vertexTransformations[objFace[2].vIdx];

                    var cross = Vector3D.Cross(b.Coordinates - a.Coordinates, c.Coordinates - a.Coordinates);
                    if (cross.LengthSquared > 0)
                    {
                        var normal = Vector3D.Normalize(cross);
                        a.UpdateNormalWithContributionFromAFace(normal);
                        b.UpdateNormalWithContributionFromAFace(normal);
                        c.UpdateNormalWithContributionFromAFace(normal);
                    }
                }

                foreach (var vertexTransformation in vertexTransformations)
                {
                    glVertices.Add(vertexTransformation.Coordinates.X);
                    glVertices.Add(vertexTransformation.Coordinates.Y);
                    glVertices.Add(vertexTransformation.Coordinates.Z);

                    glVertices.Add(vertexTransformation.Normal.X);
                    glVertices.Add(vertexTransformation.Normal.Y);
                    glVertices.Add(vertexTransformation.Normal.Z);

                    glColors.AddRange([1.0f, 0.0f, 0.0f, 1.0f]);
                }

                foreach (var objFace in objFaces)
                {
                    glIndexArray.Add((uint)objFace[0].vIdx);
                    glIndexArray.Add((uint)objFace[1].vIdx);
                    glIndexArray.Add((uint)objFace[2].vIdx);
                }
            }

            uint vao = Gl.GenVertexArray();
            Gl.BindVertexArray(vao);

            uint offsetPos = 0;
            uint offsetNormals = offsetPos + 3 * sizeof(float);
            uint vertexSize = offsetNormals + 3 * sizeof(float);

            uint vertices = Gl.GenBuffer();
            Gl.BindBuffer(BufferTargetARB.ArrayBuffer, vertices);
            Gl.BufferData(BufferTargetARB.ArrayBuffer, (ReadOnlySpan<float>)glVertices.ToArray().AsSpan(), BufferUsageARB.StaticDraw);
            Gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, vertexSize, (void*)offsetPos);
            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, true, vertexSize, (void*)offsetNormals);
            Gl.EnableVertexAttribArray(2);


            uint colors = Gl.GenBuffer();
            Gl.BindBuffer(BufferTargetARB.ArrayBuffer, colors);
            Gl.BufferData(BufferTargetARB.ArrayBuffer, (ReadOnlySpan<float>)glColors.ToArray().AsSpan(), BufferUsageARB.StaticDraw);
            Gl.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, 0, null);
            Gl.EnableVertexAttribArray(1);


            uint indices = Gl.GenBuffer();
            Gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, indices);
            Gl.BufferData(BufferTargetARB.ElementArrayBuffer, (ReadOnlySpan<uint>)glIndexArray.ToArray().AsSpan(), BufferUsageARB.StaticDraw);

            // make sure to unbind array buffer
            Gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);

            uint indexArrayLength = (uint)glIndexArray.Count;

            Gl.BindVertexArray(0);

            return new GlObject(vao, vertices, colors, indices, indexArrayLength, Gl);
        }
    }
}
