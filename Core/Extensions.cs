using HACS.Core;
using System.Linq;

namespace System.Collections.Generic
{
	public static class ListExtensions
	{
        public static List<string> Names<T>(this List<T> source) where T : INamedObject =>
            source?.Select(x => (x == null ? null : x.Name))?.ToList();
	}
}

namespace System.Reflection
{
	public static class TypeExtensions
	{
		public static MemberInfo Default(this Type t) =>
			t?.GetMember("Default", MemberTypes.Field | MemberTypes.Property, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)?.FirstOrDefault();

		public static MemberInfo GetInstanceMember(this Type t, string propertyName) =>
			t?.GetMember(propertyName, MemberTypes.Field | MemberTypes.Property, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.FirstOrDefault();
	}

	public static class MemberInfoExtensions
	{
		public static void SetValue(this MemberInfo member, object property, object value)
		{
			if (member.MemberType == MemberTypes.Property)
				((PropertyInfo)member).SetValue(property, value);
			else if (member.MemberType == MemberTypes.Field)
				((FieldInfo)member).SetValue(property, value);
			else
				throw new Exception("Property must be of type FieldInfo or PropertyInfo");
		}

		public static object GetValue(this MemberInfo member, object property)
		{
			if (member.MemberType == MemberTypes.Property)
				return ((PropertyInfo)member).GetValue(property);
			else if (member.MemberType == MemberTypes.Field)
				return ((FieldInfo)member).GetValue(property);
			else
				throw new Exception("Property must be of type FieldInfo or PropertyInfo");
		}
	}
}


