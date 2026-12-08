using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Tells <see cref="MinerVariant"/> which imported renderer holds skin, suit and the two eyes.
    /// Absent on the procedural prefabs, which keep using body material slots 0 and 1.
    /// </summary>
    public class MinerVisualBindings : MonoBehaviour
    {
        [SerializeField] private Renderer skinRenderer;
        [SerializeField] private int skinMaterialIndex;
        [SerializeField] private Renderer suitRenderer;
        [SerializeField] private int suitMaterialIndex;
        [SerializeField] private Renderer eyeL;
        [SerializeField] private Renderer eyeR;

        public Renderer SkinRenderer => skinRenderer;
        public int SkinMaterialIndex => skinMaterialIndex;
        public Renderer SuitRenderer => suitRenderer;
        public int SuitMaterialIndex => suitMaterialIndex;
        public Renderer EyeL => eyeL;
        public Renderer EyeR => eyeR;
        public bool HasSkin => skinRenderer != null;
    }
}
