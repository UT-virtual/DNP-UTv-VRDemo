// A surface that shows nothing but the main light's shadow, by darkening what is already drawn behind it. The temple's
// floor uses it: the sky projects the panorama's floor onto the scene's floor (EnvironmentPanorama.cginc), and this
// surface lays the statue's shadow over it. The shadow colour is what the floor is multiplied by where the light is fully
// blocked; the light's shadow strength lightens it.
Shader "NextGenWorkshop/Environment Shadow Receiver"
{
    Properties
    {
        _ShadowColor ("Shadow Color", Color) = (0.26, 0.28, 0.36, 1)
    }

    SubShader
    {
        // Drawn after the sky, which URP renders between the opaque and transparent queues.
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Name "ShadowReceiver"
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_instancing

            // A surface drawn over the screen cannot read the screen-space shadow texture, which holds the shadow of
            // what lies behind it; URP's own transparent surfaces sample the shadow map instead, and so does this one.
            #define _SURFACE_TYPE_TRANSPARENT 1

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShadowColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half light = MainLightRealtimeShadow(TransformWorldToShadowCoord(input.positionWS));
                // Fade out towards the shadow distance, as lit surfaces do.
                light = lerp(light, 1.0h, GetMainLightShadowFade(input.positionWS));
                return half4(lerp(_ShadowColor.rgb, 1.0h, light), 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
