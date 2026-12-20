#if INKLINK_VRCSDK
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase.Editor.BuildPipeline;

namespace InkLink
{
    /// <summary>
    /// Before a VRChat upload: if tattoos were changed in Tattoo Studio but not applied, offer to apply them now,
    /// so the uploaded avatar isn't missing the latest tattoos.
    /// </summary>
    public class InkLinkUploadCheck : IVRCSDKBuildRequestedCallback
    {
        public int callbackOrder => -100;   // before other tools build the avatar

        public bool OnBuildRequested(VRCSDKRequestedBuildType requestedBuildType)
        {
            if (requestedBuildType != VRCSDKRequestedBuildType.Avatar) return true;
            try
            {
                var pending = new List<(InkLinkProject project, SkinnedMeshRenderer body)>();
                var bodies = Object.FindObjectsOfType<SkinnedMeshRenderer>(false);   // active avatars only (only those can be uploaded)
                foreach (var guid in AssetDatabase.FindAssets("t:InkLinkProject"))
                {
                    var p = AssetDatabase.LoadAssetAtPath<InkLinkProject>(AssetDatabase.GUIDToAssetPath(guid));
                    if (!p || !p.originalMaterial || !p.layers.Any(l => l != null && l.enabled && l.image) || !p.NeedsApply) continue;
                    if (!string.IsNullOrEmpty(p.handledState) && !p.applied) continue;   // restored on purpose
                    var users = bodies.Where(b => b && b.sharedMaterials.Any(m => m && (m == p.outputMaterial ||
                                    (p.materialSlot < b.sharedMaterials.Length && b.sharedMaterials[p.materialSlot] == p.originalMaterial && m == p.originalMaterial)))).ToList();
                    if (users.Count == 1) pending.Add((p, users[0]));
                }
                if (pending.Count == 0) return true;

                string names = string.Join("\n", pending.Select(x => $"• {x.project.name}  ({x.body.transform.root.name})"));
                int choice = EditorUtility.DisplayDialogComplex("InkLink - tattoos not applied",
                    "These tattoos were changed in Tattoo Studio but not applied to the avatar yet:\n\n" + names +
                    "\n\nApply them now? (Otherwise the upload won't have your latest tattoos.)",
                    "Apply and upload", "Cancel upload", "Upload without");
                if (choice == 1) return false;
                if (choice == 2) return true;

                foreach (var (project, body) in pending)
                {
                    var avatar = body.GetComponentInParent<Animator>();
                    if (!avatar) continue;
                    using (var baker = new InkLinkBaker(avatar, body, project.materialSlot, (project.extraSlots ?? new List<int>()).ToArray(), InkLinkBaker.ResolveUvChannel(project)))
                        InkLinkApply.Apply(project, avatar, body, baker);
                }
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                return EditorUtility.DisplayDialog("InkLink", "Couldn't apply the tattoos: " + e.Message + "\n\nUpload anyway?", "Upload", "Cancel");
            }
        }
    }
}
#endif
