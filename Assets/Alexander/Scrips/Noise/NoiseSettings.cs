using UnityEngine;

[CreateAssetMenu(fileName = "NoiseSettings", menuName = "Scriptable Objects/NoiseSettings")]
public class WorleyNoiseSettings : ScriptableObject
{
    public int seed;
    [Range(1, 50)]
    public int numDivisionsA = 5;
    [Range(1, 50)]
    public int numDivisionsB = 5;
    [Range(1, 50)]
    public int numDivisionsC = 5;

    public float persistance = .5f;
    public int tile = 1;
    public bool invert = true;
}
