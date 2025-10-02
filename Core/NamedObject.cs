using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HACS.Core
{
	[JsonObject(MemberSerialization.OptIn)]
	public class NamedObject : INamedObject
	{
		static readonly Dictionary<string, INamedObject> dict = new Dictionary<string, INamedObject>();

		public static Action<INamedObject> Added;
		public static Action<INamedObject> Removed;

		/// <summary>
		/// Returns default if name is invalid or the named object is not the specified type.
		/// Throws KeyNotFoundException if name is valid but not present in dictionary.
		/// </summary>
		public static T Find<T>(string name) where T : INamedObject
		{
			if (string.IsNullOrWhiteSpace(name))
				return default;

			var entry = dict[name];     // Purposely throws KeyNotFoundException if name is not present in the dictionary.
			if (entry is T obj)
				return obj;
			if (entry is NamedObjectList list)
				return (T)list.FirstOrDefault(item => item is T);

			return default;
		}

		public static List<T> FindAll<T>() where T : INamedObject
		{
			var list = new List<T>();
			foreach (var obj in dict.Values)
			{
				if (obj is T i)
					list.Add(i);
				else if (obj is NamedObjectList l)
					l.ForEach(item => { if (item is T li) list.Add(li); });
			}
			return list;
		}

		/// <summary>
		/// Returns null if names is null.
		/// Throws an exception if any name is valid but not present in dictionary.
		/// </summary>
		public static List<T> FindAll<T>(List<string> names) where T : INamedObject
		{
			if (names is null)
				return default;
			var list = new List<T>();
			names.ForEach(name => list.Add(Find<T>(name)));
			return list;
		}

		public static List<T> FindAll<T>(Predicate<T> match) where T : INamedObject => FindAll<T>().FindAll(match);

		public static T FirstOrDefault<T>() where T : INamedObject => FindAll<T>().FirstOrDefault();

		public static T FirstOrDefault<T>(Func<T, bool> match) where T : INamedObject => FindAll<T>().FirstOrDefault(match);

		private static void remove(INamedObject o)
		{
			var name = o.Name;
			if (string.IsNullOrWhiteSpace(name))
				return;

			if (dict.ContainsKey(name))
			{
				if (dict[name] == o)
					dict.Remove(name);
				else if (dict[name] is NamedObjectList list)
				{
					list.Remove(o);
					if (list.Count == 1)
						dict[name] = list[0];
				}
			}
		}

		private static void add(INamedObject o)
		{
			var name = o.Name;
			if (string.IsNullOrWhiteSpace(name))
			{
				onRemoved(o);
				return;
			}

			if (!dict.ContainsKey(name))
			{
				dict[name] = o;
				onAdded(o);
			}
			else
			{
				var o0 = dict[name];
				if (o0 != o)
				{
					if (o0.GetType() == o.GetType())
						return;

					if (o0 is NamedObjectList list)
					{
						if (list.FirstOrDefault(x => x.GetType() == o.GetType()) != null)
							return;
					}
					else
						list = new NamedObjectList(o0);

					list.Add(o);
					dict[name] = list;
					onAdded(o);
				}
			}
		}

		[JsonProperty(Order = -99), JsonRequired]
		public virtual string Name
				{
			get => _Name;
			set
				{
				remove(this);
				_Name = value;
				add(this);
			}
		}
		string _Name;

		~NamedObject() => remove(this);

		private static void onAdded(INamedObject obj) =>
			Added?.Invoke(obj);

		private static void onRemoved(INamedObject obj) =>
			Removed?.Invoke(obj);

		public override string ToString() => Name;

		internal class NamedObjectList : List<INamedObject>, INamedObject
		{
			public string Name { get; set; }

			public NamedObjectList(INamedObject o)
			{
				Name = o.Name;
				Add(o);
			}
		}
	}
}
