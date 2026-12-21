using System;
using Silk.NET.Maths;

namespace VirtualPathCore.Helpers
{
    /// <summary>
    /// 数学扩展方法的集合，提供额外的矩阵和向量操作
    /// </summary>
    public static class MathExtensions
    {
        /// <summary>
        /// 计算给定 4x4 矩阵的逆矩阵
        /// </summary>
        /// <typeparam name="T">矩阵元素的类型，必须满足特定的约束条件</typeparam>
        /// <param name="value">要计算逆矩阵的矩阵</param>
        /// <returns>计算得到的逆矩阵</returns>
        public static Matrix4X4<T> Invert<T>(this Matrix4X4<T> value) where T : unmanaged, IFormattable, IEquatable<T>, IComparable<T>
        {
            Matrix4X4.Invert(value, out Matrix4X4<T> result);
            return result;
        }

        /// <summary>
        /// 将四元数转换为欧拉角
        /// </summary>
        /// <param name="rotation">要转换的四元数</param>
        /// <returns>转换后的欧拉角向量，其中 x 是俯仰，y 是偏航，z 是滚转</returns>
        public static Vector3D<float> ToEulerAngles(this Quaternion<float> rotation)
        {
            float yaw = MathF.Atan2(2.0f * (rotation.Y * rotation.W + rotation.X * rotation.Z), 1.0f - 2.0f * (rotation.X * rotation.X + rotation.Y * rotation.Y));
            float pitch = MathF.Asin(2.0f * (rotation.X * rotation.W - rotation.Y * rotation.Z));
            float roll = MathF.Atan2(2.0f * (rotation.X * rotation.Y + rotation.Z * rotation.W), 1.0f - 2.0f * (rotation.X * rotation.X + rotation.Z * rotation.Z));

            // 如果结果为 NaN 或无穷，则将该值设置为 0
            if (float.IsNaN(yaw) || float.IsInfinity(yaw))
            {
                yaw = 0;
            }

            if (float.IsNaN(pitch) || float.IsInfinity(pitch))
            {
                pitch = 0;
            }

            if (float.IsNaN(roll) || float.IsInfinity(roll))
            {
                roll = 0;
            }

            return new Vector3D<float>(pitch, yaw, roll);
        }

        /// <summary>
        /// 将欧拉角转换为四元数
        /// </summary>
        /// <param name="eulerAngles">要转换的欧拉角向量，其中 x 是俯仰，y 是偏航，z 是滚转</param>
        /// <returns>转换后的四元数</returns>
        public static Quaternion<float> ToQuaternion(this Vector3D<float> eulerAngles)
        {
            return Quaternion<float>.CreateFromYawPitchRoll(eulerAngles.Y, eulerAngles.X, eulerAngles.Z);
        }
    }
}
