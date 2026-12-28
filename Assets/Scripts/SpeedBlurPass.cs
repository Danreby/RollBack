using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

// Passe de tela do borrão de velocidade. Entra na fila só nos frames em que há velocidade (SpeedEffects), então
// parado ou andando não custa nada e o renderer do projeto não precisa de mudança.
public class SpeedBlurPass : ScriptableRenderPass
{
    private static readonly int BlurId = Shader.PropertyToID("_SpeedBlur");

    private readonly Material material;

    public SpeedBlurPass(Material material)
    {
        this.material = material;
        renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
        requiresIntermediateTexture = true; // lê a cor da câmera: não pode estar desenhando direto na tela
    }

    // center: ponto de fuga na tela (0 a 1); strength: fração do caminho até ele que a borda escorre
    public void Setup(Vector2 center, float strength, float clearRadius)
    {
        material.SetVector(BlurId, new Vector4(center.x, center.y, strength, clearRadius));
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        var resources = frameData.Get<UniversalResourceData>();
        if (material == null || resources.isActiveTargetBackBuffer)
            return;

        TextureHandle source = resources.activeColorTexture;
        TextureDesc desc     = renderGraph.GetTextureDesc(source);
        desc.name            = "_SpeedBlur";
        desc.clearBuffer     = false;
        TextureHandle target = renderGraph.CreateTexture(desc);

        renderGraph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, target, material, 0), "Speed Blur");
        resources.cameraColor = target;
    }
}
