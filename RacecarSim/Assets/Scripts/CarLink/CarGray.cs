using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shows a car in plain gray while its position is uncertain, and in its own colors otherwise.
/// </summary>
public class CarGray : MonoBehaviour
{
    #region Constants
    private static readonly Color gray = new Color(0.5f, 0.5f, 0.5f, 1);
    #endregion

    #region Public Interface
    public bool IsGray { get; private set; }

    /// <summary>
    /// Switches every part between gray and the materials it has when turned gray.
    /// </summary>
    public void Set(bool isGray)
    {
        if (isGray == this.IsGray)
        {
            return;
        }
        this.IsGray = isGray;
        if (isGray)
        {
            foreach (MeshRenderer part in this.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material[] own = part.sharedMaterials;
                if (own.Length == 0 || own[0] == null)
                {
                    continue;
                }
                if (this.material == null)
                {
                    this.material = new Material(own[0]) { name = "Uncertain car", mainTexture = null, color = CarGray.gray };
                    this.material.DisableKeyword("_EMISSION");
                    this.material.SetFloat("_Metallic", 0);
                }
                this.parts.Add((part, own));
                Material[] grays = new Material[own.Length];
                for (int i = 0; i < grays.Length; i++)
                {
                    grays[i] = this.material;
                }
                part.sharedMaterials = grays;
            }
            return;
        }
        foreach ((MeshRenderer part, Material[] own) in this.parts)
        {
            if (part != null)
            {
                part.sharedMaterials = own;
            }
        }
        this.parts.Clear();
    }
    #endregion

    private readonly List<(MeshRenderer part, Material[] own)> parts = new List<(MeshRenderer part, Material[] own)>();
    private Material material;

    private void OnDestroy()
    {
        if (this.material != null)
        {
            Object.Destroy(this.material);
        }
    }
}
