Shader "Ward0/UVReveal"
{
    Properties
    {
        _AnomalyType ("Anomaly Type (0=None,1=Veins,2=Scratches,3=Splash)", Float) = 0
        _AnomalyIntensity ("Anomaly Intensity", Range(0, 1)) = 0.9
        _SurfaceRole ("Surface Role (0=Skin, 1=Uniform)", Float) = 0
        _SurfaceOffset ("Normal Offset (m)", Range(0, 0.005)) = 0.0012
        _PatternSeed ("Pattern Seed", Float) = 1.0
        _MinerRootPos ("Miner Root World Pos (xyz) & Height (w)", Vector) = (0, 0, 0, 1.75)
        _VeinColor ("Neurotoxic Veins Color", Color) = (0.30, 0.76, 0.70, 1)
        _ScratchColor ("Self-Scratch Marks Color", Color) = (0.56, 0.40, 0.84, 1)
        _BruiseColor ("Scratch Bruise Halo Color", Color) = (0.30, 0.16, 0.48, 1)
        _SplashColor ("Chemical Splash Color", Color) = (0.54, 0.74, 0.30, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+50"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "UVRevealForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // Global UV inspection beam uniforms driven every frame by UVScannerTool.
            float4 _UVLightPos;
            float4 _UVLightDir;
            float4 _UVLightParams; // x = cos(outerHalf), y = cos(innerHalf), z = range, w = activeIntensity

            CBUFFER_START(UnityPerMaterial)
                float _AnomalyType;
                float _AnomalyIntensity;
                float _SurfaceRole;
                float _SurfaceOffset;
                float _PatternSeed;
                float4 _MinerRootPos;
                float4 _VeinColor;
                float4 _ScratchColor;
                float4 _BruiseColor;
                float4 _SplashColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // ------------------------------------------------------------ Compact procedural noise helpers
            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float2 Hash22(float2 p)
            {
                float n = sin(dot(p, float2(41.0, 289.0)));
                return frac(float2(262144.0, 32768.0) * n);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float Fbm(float2 p)
            {
                float v = 0.0;
                float a = 0.5;
                float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
                for (int i = 0; i < 4; i++)
                {
                    v += a * ValueNoise(p);
                    p = mul(rot, p) * 2.03 + float2(17.1, 31.7);
                    a *= 0.5;
                }
                return v;
            }

            float RidgedVein(float2 p)
            {
                float n = ValueNoise(p);
                return 1.0 - abs(2.0 * n - 1.0);
            }

            // ------------------------------------------------------------ Pattern 1: Neurotoxic Veins
            void EvaluateVeins(float2 uv, float h01, float armRadial, float seed, out float3 col, out float alpha)
            {
                // Skin only; strongest across face, neck, and hands/forearms.
                if (_SurfaceRole > 0.5)
                {
                    col = 0.0;
                    alpha = 0.0;
                    return;
                }

                float headNeck = smoothstep(0.75, 0.84, h01);
                float handsArms = smoothstep(0.36, 0.46, h01) * (1.0 - smoothstep(0.65, 0.74, h01)) * (0.45 + 0.55 * armRadial);
                float region = saturate(max(headNeck, handsArms * 0.92));
                region = max(region, 0.22); // Subtle fallback visibility on any exposed skin

                float2 offset = float2(seed * 1.37, seed * 2.13);
                float2 p = uv * 15.0 + offset;
                float2 warp = float2(Fbm(p * 0.75), Fbm(p * 0.75 + float2(5.2, 1.3)));
                float2 pw = p + (warp - 0.5) * 2.4;

                float trunk = pow(saturate(RidgedVein(pw * 0.85)), 7.5);
                float branch = pow(saturate(RidgedVein(pw * 1.95 + float2(3.1, 7.4))), 9.0);
                float cap = pow(saturate(RidgedVein(pw * 3.80 + float2(9.2, 2.6))), 10.0) * 0.55;

                // Patchy anatomical spread so veins cluster organically rather than covering 100% evenly.
                float spread = smoothstep(0.28, 0.72, Fbm(uv * 5.0 + offset * 0.4));
                float veins = saturate((trunk + branch * 0.85 + cap) * (0.45 + 0.85 * spread));

                float pulse = 0.92 + 0.08 * sin(_Time.y * 2.4 + seed);
                col = _VeinColor.rgb * pulse;
                alpha = saturate(veins * region * 1.15);
            }

            // ------------------------------------------------------------ Pattern 2: Self-Scratch Marks
            void EvaluateScratches(float2 uv, float h01, float armRadial, float seed, out float3 col, out float alpha)
            {
                // Skin only; concentrated on neck, cheeks, and forearms.
                if (_SurfaceRole > 0.5)
                {
                    col = 0.0;
                    alpha = 0.0;
                    return;
                }

                float neckCheeks = smoothstep(0.76, 0.83, h01) * (1.0 - smoothstep(0.94, 0.99, h01));
                float forearms = smoothstep(0.40, 0.49, h01) * (1.0 - smoothstep(0.67, 0.75, h01)) * (0.45 + 0.55 * armRadial);
                float region = saturate(max(neckCheeks, forearms));
                region = max(region, 0.16);

                float2 offset = float2(seed * 2.41, seed * 0.83);
                // Rotate UV space slightly so scratches run diagonally like fingernails across neck/cheeks/arms.
                float2x2 rot = float2x2(0.866, -0.5, 0.5, 0.866);
                float2 p = mul(rot, uv * 12.0 + offset);

                // Cluster mask: isolated scratch groups rather than uniform stripes.
                float2 cellId = floor(p * 0.45);
                float2 cellUv = frac(p * 0.45) - 0.5;
                float cellRnd = Hash21(cellId + seed);
                float hasCluster = step(0.42, cellRnd);

                // Slight per-cluster angle variation
                float ang = (Hash21(cellId * 1.9 + 3.1) - 0.5) * 1.1;
                float ca = cos(ang), sa = sin(ang);
                float2 q = float2(ca * cellUv.x - sa * cellUv.y, sa * cellUv.x + ca * cellUv.y);

                // 3-4 parallel thin scratch lines tapered at both ends
                float lengthMask = smoothstep(0.44, 0.16, abs(q.y));
                float widthMask = smoothstep(0.28, 0.10, abs(q.x));
                float wobble = (ValueNoise(float2(q.y * 10.0, cellRnd * 13.0)) - 0.5) * 0.025;
                float stripes = abs(sin((q.x + wobble) * 34.0));
                float grooves = pow(saturate(1.0 - stripes), 5.5) * lengthMask * widthMask * hasCluster;

                // Secondary overlapping fine scratches
                float2 p2 = mul(float2x2(0.5, 0.866, -0.866, 0.5), uv * 16.0 - offset);
                float cluster2 = smoothstep(0.56, 0.74, Fbm(uv * 7.5 + offset));
                float fine = pow(saturate(1.0 - abs(sin(p2.x * 8.5 + ValueNoise(p2) * 1.6))), 8.0) * cluster2 * 0.65;

                float bruise = smoothstep(0.42, 0.06, length(q * float2(1.4, 1.0))) * hasCluster * 0.42;
                float lines = saturate(grooves * 1.35 + fine);

                col = lerp(_BruiseColor.rgb, _ScratchColor.rgb, saturate(lines * 1.25));
                alpha = saturate((lines + bruise) * region);
            }

            // ------------------------------------------------------------ Pattern 3: Chemical Splash
            void EvaluateChemicalSplash(float2 uv, float h01, float armRadial, float seed, out float3 col, out float alpha)
            {
                float region;
                if (_SurfaceRole > 0.5)
                {
                    // Uniform / coveralls: concentrated on torso, chest, and upper waist.
                    region = smoothstep(0.42, 0.54, h01) * (1.0 - smoothstep(0.84, 0.92, h01));
                    region = max(region, 0.25);
                }
                else
                {
                    // Skin: secondary splash spatter on lower face/jaw and forearms/hands.
                    float lowerFace = smoothstep(0.79, 0.84, h01) * (1.0 - smoothstep(0.90, 0.95, h01));
                    float handsArms = smoothstep(0.38, 0.48, h01) * (1.0 - smoothstep(0.64, 0.73, h01)) * (0.45 + 0.55 * armRadial);
                    region = saturate(max(lowerFace * 0.85, handsArms * 0.90));
                }

                float2 offset = float2(seed * 3.17, seed * 1.59);
                float2 p = uv * (_SurfaceRole > 0.5 ? 7.5 : 10.5) + offset;
                float2 warp = float2(Fbm(p * 1.3), Fbm(p * 1.3 + float2(4.7, 8.1)));
                float blotchField = Fbm(p + (warp - 0.5) * 1.45);
                float blotch = smoothstep(0.55, 0.64, blotchField);

                // Irregular matte edge ring + droplet spatter
                float rim = smoothstep(0.52, 0.59, blotchField) * (1.0 - smoothstep(0.61, 0.70, blotchField)) * 0.35;

                float2 spGrid = uv * 28.0 + offset * 1.7;
                float2 spId = floor(spGrid);
                float2 spF = frac(spGrid);
                float2 spRnd = Hash22(spId);
                float dropDist = length(spF - (0.25 + 0.5 * spRnd));
                float dropSize = 0.06 + 0.14 * Hash21(spId + 9.3);
                float droplet = smoothstep(dropSize, dropSize * 0.35, dropDist) * step(0.62, Hash21(spId + 4.1));
                float spatterZone = smoothstep(0.36, 0.60, blotchField);
                float spatter = droplet * spatterZone;

                float matteVariation = 0.82 + 0.18 * ValueNoise(uv * 32.0 + offset);
                col = _SplashColor.rgb * matteVariation;
                alpha = saturate((blotch * 0.85 + rim + spatter * 0.90) * region);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 nrmWS = normalize(TransformObjectToWorldNormal(input.normalOS));
                posWS += nrmWS * _SurfaceOffset;

                output.positionWS = posWS;
                output.normalWS = nrmWS;
                output.positionCS = TransformWorldToHClip(posWS);
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // Strictly 100% invisible when UV light is off or no anomaly is assigned.
                if (_UVLightParams.w <= 0.001 || _AnomalyType < 0.5 || _AnomalyIntensity <= 0.001)
                {
                    discard;
                }

                float3 toFrag = input.positionWS - _UVLightPos.xyz;
                float dist = length(toFrag);
                float range = max(_UVLightParams.z, 0.01);
                if (dist >= range)
                {
                    discard;
                }

                float3 lightToFrag = toFrag / max(dist, 0.0001);
                float3 lightDir = normalize(_UVLightDir.xyz);
                float spotCos = dot(lightToFrag, lightDir);

                float cosOuter = min(_UVLightParams.x, _UVLightParams.y - 0.0001);
                float cosInner = max(_UVLightParams.y, cosOuter + 0.0001);
                float coneAtten = smoothstep(cosOuter, cosInner, spotCos);
                if (coneAtten <= 0.001)
                {
                    discard;
                }

                float distAtten = 1.0 - smoothstep(range * 0.22, range, dist);
                distAtten *= distAtten;

                float3 nWS = normalize(input.normalWS);
                float ndotl = saturate(dot(nWS, -lightToFrag) * 1.15 + 0.12);
                float uvBeam = coneAtten * distAtten * ndotl * _UVLightParams.w;
                if (uvBeam <= 0.001)
                {
                    discard;
                }

                float3 relPos = input.positionWS - _MinerRootPos.xyz;
                float minerH = max(_MinerRootPos.w, 1.40);
                float h01 = saturate(relPos.y / minerH);
                float armRadial = smoothstep(0.14, 0.26, length(relPos.xz));

                float3 patCol = 0.0;
                float patAlpha = 0.0;

                if (_AnomalyType < 1.5)
                {
                    EvaluateVeins(input.uv, h01, armRadial, _PatternSeed, patCol, patAlpha);
                }
                else if (_AnomalyType < 2.5)
                {
                    EvaluateScratches(input.uv, h01, armRadial, _PatternSeed, patCol, patAlpha);
                }
                else
                {
                    EvaluateChemicalSplash(input.uv, h01, armRadial, _PatternSeed, patCol, patAlpha);
                }

                float finalAlpha = saturate(patAlpha * _AnomalyIntensity * uvBeam * 0.92);
                if (finalAlpha <= 0.005)
                {
                    discard;
                }

                // Keep RGB below bloom threshold (1.1) for grounded analog fluorescence, never pure white neon.
                float3 finalCol = min(patCol * (0.88 + 0.16 * uvBeam), float3(0.94, 0.94, 0.94));
                return half4((half3)finalCol, (half)finalAlpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
