// Color por vértice con luz difusa simple: todo el arte voxel va con este material.
Shader "Autoball/VoxelLit"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Lambert fullforwardshadows
        struct Input { float4 color : COLOR; };
        void surf (Input IN, inout SurfaceOutput o) { o.Albedo = IN.color.rgb; }
        ENDCG
    }
    FallBack "Diffuse"
}
