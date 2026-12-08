using System.Collections;
using System.Collections.Generic;
using Unity.Cinemachine;
using Unity.Collections.Tests.CoreCLR.TestJobs;
using Unity.Mathematics;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.Rendering;

public class scr_NoiseGenerator : MonoBehaviour
{
    const int computeThreadGroupSize = 8;
    [SerializeField] private const string detailNoiseName = "DetailNoise";
    [SerializeField] private const string shapeNoiseName = "ShapeNoise";

    public enum CloudeNoiseType { Shape, Detail}
    public enum TextureChannel { R, G, B, A}

    [Header("Editor Settings")]
    [SerializeField] private CloudeNoiseType activeTextureType;
    [SerializeField] private TextureChannel activeChannel;
    [SerializeField] private bool autoUpdate;
    [SerializeField] private bool logComputeTime;

    [Header("Noise Setting")]
    [SerializeField] private int shapeResolution = 132;
    [SerializeField] private int detailResolution = 32;

    [SerializeField] private WorleyNoiseSettings[] shapeSettings;
    [SerializeField] private WorleyNoiseSettings[] detailSettings;
    [SerializeField] private ComputeShader noiseCompute;
    [SerializeField] private ComputeShader copy;

    [Header("Viewer Settings")]
    [SerializeField] private bool viewerEnabled;
    [SerializeField] private bool viewerGreyscale;
    [SerializeField] private bool viewerShowAllChannels;
    [Range(0, 1)]
    [SerializeField] private float viewerSliceDeph;
    [Range(1, 5)]
    [SerializeField] private float viewerTileAmount = 1;
    [Range(0, 1)]
    [SerializeField] private float viewSize = 1;

    //Internal
    List<ComputeBuffer> buffersToRelease;
    bool updateNoise;

    [HideInInspector]
    private bool showSetingsEditior = true;
    [SerializeField, HideInInspector]
    private RenderTexture shapeTexture;
    [SerializeField, HideInInspector]
    private RenderTexture detailTexture;

    private void UpdateNoise()
    {
        ValidateParamaters();
        CreateTexture (ref shapeTexture, shapeResolution, shapeNoiseName);
        CreateTexture (ref detailTexture, detailResolution, detailNoiseName);

        if (updateNoise && noiseCompute)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew ();

            updateNoise = false;
            WorleyNoiseSettings activeSettings = ActiveSettings;
            if (activeSettings == null)
            {
                return;
            }

            buffersToRelease = new List<ComputeBuffer>();

            int activeTextureResolution = ActiveTexture.width;

            //Set values:
            noiseCompute.SetFloat ("persistance", activeSettings.persistance);
            noiseCompute.SetInt("resolution", activeTextureResolution);
            noiseCompute.SetVector("channelMask", ChannelMask);

            // Set noise gen kernel data:
            noiseCompute.SetTexture(0, "Result", ActiveTexture);
            var minMaxBuffer = CreateBuffer(new int[] { int.MaxValue, 0 }, sizeof(int), "minMax", 0);
            UpdateWorley(ActiveSettings);
            noiseCompute.SetTexture(0, "Result", ActiveTexture);
            // var noiseValuesBuffer = Create (activeNoiseValues, sizeof (float) * 4, "values");

            // Dispatch noise gen kernel
            int numThreadGroups = Mathf.CeilToInt(activeTextureResolution / (float)computeThreadGroupSize);
            noiseCompute.Dispatch(0, numThreadGroups, numThreadGroups, numThreadGroups);

            //Set normalization kernel data:
            noiseCompute.SetBuffer (1, "minMax", minMaxBuffer);
            noiseCompute.SetTexture(1, "Result", ActiveTexture);
            //Dispatch normalization kernel
            noiseCompute.Dispatch (1, numThreadGroups, numThreadGroups, numThreadGroups );

            if (logComputeTime)
            {
                var minMax = new int[2];
                minMaxBuffer.GetData (minMax);

                Debug.Log($"noise Geration: {timer.ElapsedMilliseconds}ms");
            }

            foreach (var buffer in buffersToRelease)
            {
                buffer.Release();
            }
        }

    }

    private void Load (string saveName, RenderTexture target)
    {
        string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        saveName = sceneName + "_" + saveName;
        Texture3D savedTex = (Texture3D) Resources.Load (saveName);

        if (savedTex != null && savedTex.width == target.width)
        {
            copy.SetTexture(0, "tex", savedTex);
            copy.SetTexture(0, "renderTex", target);
            int numThreadGroups = Mathf.CeilToInt(savedTex.width / 8f);
            copy.Dispatch(0, numThreadGroups, numThreadGroups, numThreadGroups);
        }
    }

    private RenderTexture ActiveTexture 
    {get
        {
            return (activeTextureType == CloudeNoiseType.Shape) ? shapeTexture : detailTexture;
        } 
    }

    private WorleyNoiseSettings ActiveSettings
    { get
        {
            WorleyNoiseSettings[] settings = (activeTextureType == CloudeNoiseType.Shape) ? shapeSettings : detailSettings;
            int activeChannelIndex = (int)activeChannel;
            if (activeChannelIndex >= settings.Length)
            {
                return null;
            }
            return settings[activeChannelIndex];
        }
    }

    private Vector4 ChannelMask
    {
        get
        {
            Vector4 channelweight = new Vector4(
                (activeChannel == scr_NoiseGenerator.TextureChannel.R) ? 1 : 0,
                (activeChannel == scr_NoiseGenerator.TextureChannel.G) ? 1 : 0,
                (activeChannel == scr_NoiseGenerator.TextureChannel.B) ? 1 : 0,
                (activeChannel == scr_NoiseGenerator.TextureChannel.A) ? 1 : 0
            );
            return channelweight;
        }
    }
    
    void UpdateWorley (WorleyNoiseSettings settings)
    {
        var prng = new System.Random(settings.seed);
        CreateWorleyPointsBuffer(prng, settings.numDivisionsA, "pointsA");
        CreateWorleyPointsBuffer(prng, settings.numDivisionsB, "pointsB");
        CreateWorleyPointsBuffer(prng, settings.numDivisionsC, "pointsC");

        noiseCompute.SetInt ("numCellsA", settings.numDivisionsA);
        noiseCompute.SetInt ("numCellsB", settings.numDivisionsB);
        noiseCompute.SetInt ("numCellsC", settings.numDivisionsC);
        noiseCompute.SetBool ("invertNoise", settings.invert);
        noiseCompute.SetInt ("tile", settings.tile);
    }

    void CreateWorleyPointsBuffer (System.Random prng, int numCellsPerAxis, string bufferName)
    {
        var points = new Vector3[numCellsPerAxis * numCellsPerAxis * numCellsPerAxis];
        float cellSize = 1f / numCellsPerAxis;

        for (int x = 0; x < numCellsPerAxis; x++)
        {
            for (int y = 0; y < numCellsPerAxis; y++)
            {
                for (int z = 0; z < numCellsPerAxis; z++)
                {
                    float randomX = (float)prng.NextDouble();
                    float randomY = (float)prng.NextDouble();
                    float randomZ = (float)prng.NextDouble();
                    Vector3 randomOffset = new Vector3(randomX, randomY, randomZ) * cellSize;
                    Vector3 cellCorner = new Vector3(x, y, z) * cellSize;

                    int index = x + numCellsPerAxis * (y + z * numCellsPerAxis);
                    points[index] = cellCorner + randomOffset;
                }
            }
        }

        CreateBuffer (points, sizeof  (float) * 3, bufferName);
    }

    // Create buffer with some data, and set in shader. Aslo add to list to buffers to be released
    ComputeBuffer CreateBuffer (System.Array data, int stride, string bufferName, int kernel = 0)
    {
        var buffer = new ComputeBuffer(data.Length, stride, ComputeBufferType.Structured);
        buffersToRelease.Add(buffer);
        buffer.SetData (data);
        noiseCompute.SetBuffer (kernel, bufferName, buffer);
        return buffer;
    }

    void CreateTexture (ref RenderTexture texture, int resolution, string name)
    {
        var format = UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_UNorm;
        if (texture == null || !texture.IsCreated () || texture.width != resolution || texture.height != resolution || texture.volumeDepth != resolution || texture.graphicsFormat != format)
        {
            if (texture != null)
            {
                texture.Release ();
            }
            texture = new RenderTexture(resolution, resolution, 0);
            texture.graphicsFormat = format;
            texture.volumeDepth = resolution;
            texture.enableRandomWrite = true;
            texture.dimension = UnityEngine.Rendering.TextureDimension.Tex3D;
            texture.name = name;

            texture.Create();
            Load (name, texture);
        }

        texture.wrapMode = TextureWrapMode.Repeat;
        texture.filterMode = FilterMode.Bilinear;
    }

    private void ManualUpdate ()
    {
        updateNoise = true;
        UpdateNoise();
    }

    private void OnValidate()
    {
        
    }

    private void ActiveNoiseSettingsChanged()
    {
        if (autoUpdate)
        {
            updateNoise = true;
        }
    }

    void ValidateParamaters ()
    {
        detailResolution = Mathf.Max (1, detailResolution);
        shapeResolution = Mathf.Max (1, shapeResolution);
    }
}
