// Sampling shared by the environment sky (EnvironmentCrossfadePanorama.shader) and its snapshot
// (EnvironmentPanoramaSnapshot.shader): two equirectangular (2:1) panoramas, each with its own exposure, rotation and
// ground projection.
//
// Direction and UV are related by
//   u = frac(atan2(x, z) / 2pi + rotation / 360 + 0.5),  v = asin(y) / pi + 0.5
// and its inverse DirectionFromUv (rotation 0). EnvironmentPresetTests keeps a C# copy of both, and of
// GroundProjectedDirection, to check them.
#ifndef NEXTGENWORKSHOP_ENVIRONMENT_PANORAMA_INCLUDED
#define NEXTGENWORKSHOP_ENVIRONMENT_PANORAMA_INCLUDED

#include "UnityCG.cginc"

sampler2D _PanoramaA;
sampler2D _PanoramaB;
float _Blend;
float _ExposureA;
float _ExposureB;
float _RotationA;
float _RotationB;
// Ground projection (GroundProjectionSettings): xyz is the point on the floor below the panorama's camera, w the camera's
// height above it; w = 0 leaves the panorama infinitely far away. The shape holds the distance of its surroundings (x)
// and the eye range (y).
float4 _GroundA;
float4 _GroundB;
float4 _GroundShapeA;
float4 _GroundShapeB;

// The longitude from atan2 wraps from 1 to 0 at the back of the sphere. Plain tex2D would see a full-width UV
// derivative there and pick the smallest mip, drawing a seam line. Compare the derivative of u with that of a copy
// whose wrap is half a turn away, and use the smaller one for the mip selection (Tarini's method).
float3 SamplePanorama(sampler2D panorama, float3 direction, float rotation)
{
    direction = normalize(direction);
    float longitude = atan2(direction.x, direction.z) / (2.0 * UNITY_PI) + rotation / 360.0;
    float latitude = asin(clamp(direction.y, -1.0, 1.0)) / UNITY_PI + 0.5;
    float u = frac(longitude + 0.5);
    float uShifted = frac(longitude) - 0.5;
    float2 dx = float2(ddx(u), ddx(latitude));
    float2 dy = float2(ddy(u), ddy(latitude));
    float dxShifted = ddx(uShifted);
    float dyShifted = ddy(uShifted);
    dx.x = abs(dx.x) <= abs(dxShifted) ? dx.x : dxShifted;
    dy.x = abs(dy.x) <= abs(dyShifted) ? dy.x : dyShifted;
    return tex2Dgrad(panorama, float2(u, latitude), dx, dy).rgb;
}

// The direction from the panorama's camera to what a view ray from the eye meets, so the panorama's floor lies on the
// scene's floor instead of at infinity. The ray stops at the floor plane or at the sphere of the given radius around the
// panorama's camera, whichever comes first; the two meet in a circle, so the image has no seam. Seen from the camera's own
// position the direction is unchanged. An eye below the floor sees only the sphere. An eye further than the eye range
// from the camera, horizontally, counts as being at the edge of the range at its own height: the sphere is never seen
// from outside, and the sky follows the eye beyond the range as an ordinary sky would.
float3 GroundProjectedDirection(float3 eye, float3 direction, float4 ground, float4 shape)
{
    if (ground.w <= 0.0)
    {
        return direction;
    }
    float radius = shape.x;
    float eyeRange = shape.y;
    direction = normalize(direction);
    float3 offset = eye - (ground.xyz + float3(0.0, ground.w, 0.0));
    float horizontal = length(offset.xz);
    if (horizontal > eyeRange)
    {
        offset.xz *= eyeRange / horizontal;
    }
    float halfB = dot(offset, direction);
    float c = dot(offset, offset) - radius * radius;
    float distance = -halfB + sqrt(max(halfB * halfB - c, 0.0));
    float eyeHeight = offset.y + ground.w;
    if (direction.y < 0.0 && eyeHeight > 0.0)
    {
        distance = min(distance, eyeHeight / -direction.y);
    }
    return offset + direction * distance;
}

float3 BlendPanoramas(float3 directionA, float3 directionB)
{
    float3 source = SamplePanorama(_PanoramaA, directionA, _RotationA) * exp2(_ExposureA);
    float3 target = SamplePanorama(_PanoramaB, directionB, _RotationB) * exp2(_ExposureB);
    return lerp(source, target, _Blend);
}

// The sky seen from the eye along a view direction, with each panorama's floor on the scene's floor.
float3 BlendedSky(float3 eye, float3 direction)
{
    return BlendPanoramas(
        GroundProjectedDirection(eye, direction, _GroundA, _GroundShapeA),
        GroundProjectedDirection(eye, direction, _GroundB, _GroundShapeB));
}

// Inverse of the mapping in SamplePanorama for rotation 0: the direction that an equirectangular texel looks along.
float3 DirectionFromUv(float2 uv)
{
    float longitude = (uv.x - 0.5) * 2.0 * UNITY_PI;
    float latitude = (uv.y - 0.5) * UNITY_PI;
    float latitudeCos = cos(latitude);
    return float3(sin(longitude) * latitudeCos, sin(latitude), cos(longitude) * latitudeCos);
}

#endif
