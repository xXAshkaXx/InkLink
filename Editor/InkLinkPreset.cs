using System.Collections.Generic;
using UnityEngine;

namespace InkLink
{
    /// <summary>
    /// One or more tattoos saved with all their settings (image, body part, place, size, glow...), ready to put on any
    /// humanoid avatar in one click. Placement is stored per body part, so it carries over to other avatars;
    /// Path tattoos keep their clicked points, which fit the avatar they were drawn on best.
    /// </summary>
    [CreateAssetMenu(menuName = "InkLink/Tattoo Preset", fileName = "New InkLink Preset")]
    public class InkLinkPreset : ScriptableObject
    {
        [TextArea(2, 4)] public string note = "";
        public List<InkLayer> layers = new List<InkLayer>();
    }
}
