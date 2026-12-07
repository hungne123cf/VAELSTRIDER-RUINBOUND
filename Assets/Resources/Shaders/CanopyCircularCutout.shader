Shader "Vaelstrider/CanopyCircularCutout"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _CutoutCenter ("Cutout Center (World XY)", Vector) = (0,0,0,0)
        _CutoutRadius ("Cutout Radius", Float) = 1.55
        _CutoutSoftness ("Cutout Softness", Float) = 0.55
        _CutoutStrength ("Cutout Strength", Range(0, 1)) = 0
        _MinAlpha ("Min Alpha Inside Circle", Range(0.05, 0.85)) = 0.22
        _SnowBlend ("Winter Snow Blend", Range(0, 1)) = 0
        _SnowColor ("Winter Snow Color", Color) = (0.91, 0.96, 1.0, 1.0)
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex   : SV_POSITION;
                fixed4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                float2 worldPos : TEXCOORD1;
            };

            sampler2D _MainTex;
            fixed4 _Color;
            float4 _CutoutCenter;
            float _CutoutRadius;
            float _CutoutSoftness;
            float _CutoutStrength;
            float _MinAlpha;
            float _SnowBlend;
            fixed4 _SnowColor;

            v2f vert(appdata_t IN)
            {
                v2f OUT;
                OUT.vertex = UnityObjectToClipPos(IN.vertex);
                OUT.texcoord = IN.texcoord;
                OUT.color = IN.color * _Color;
                float4 wp = mul(unity_ObjectToWorld, IN.vertex);
                OUT.worldPos = wp.xy;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, IN.texcoord) * IN.color;
                c.rgb = lerp(c.rgb, _SnowColor.rgb, _SnowBlend);

                // Vòng tròn nhìn xuyên thấu mượt mà quanh thân Player khi thực sự đứng sau tán lá
                float dist = distance(IN.worldPos, _CutoutCenter.xy);
                float innerR = max(0.05, _CutoutRadius - _CutoutSoftness);
                float circleMask = smoothstep(innerR, _CutoutRadius, dist);
                float alphaFactor = lerp(1.0, lerp(_MinAlpha, 1.0, circleMask), _CutoutStrength);
                c.a *= alphaFactor;

                return c;
            }
            ENDCG
        }
    }
}
