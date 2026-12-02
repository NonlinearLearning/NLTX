using System.Numerics;

namespace Terraria.Share.Physics;

/// <summary>Tile-bounce reflection formula, shared by the response system and verification.</summary>
/// <remarks>
/// 反射是内容契约的一部分（方向对不对就是行为对不对），因此它有一个可直接调用的入口：
/// 验证不必"跑一帧再看速度"才能断言反弹方向。
/// </remarks>
public static class PhysicsTileReflection
{
  /// <summary>Reflects velocity across the contact normal and scales it by the content factor.</summary>
  /// <remarks>法线为零时退化为纯缩放：没有接触法线就没有可反射的方向。</remarks>
  public static Vector2 Reflect(Vector2 incoming, Vector2 normal, float speedScale)
  {
    if (!(normal.LengthSquared() > 0f))
    {
      return incoming * speedScale;
    }

    Vector2 reflected = incoming - 2f * Vector2.Dot(incoming, normal) * normal;
    return reflected * speedScale;
  }
}
