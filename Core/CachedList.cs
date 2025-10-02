using System;
using System.Collections.Generic;

namespace HACS.Core
{
	/// <summary>
	/// Maintains a current list of NamedObjects of the given type.
	/// </summary>
	/// <typeparam name="T"></typeparam>
	public class CachedList<T> : List<T> where T : INamedObject
	{
		protected Predicate<T> Predicate { get; set; }

		public CachedList() : this(_ => true) { }

		public CachedList(Predicate<T> predicate)
		{
			Predicate = predicate;
			NamedObject.Added += OnNamedObjectAdded;
			NamedObject.Removed += OnNamedObjectRemoved;
			NamedObject.FindAll(Predicate)?.ForEach(item => Add(item));
		}

		~CachedList()
				{
			NamedObject.Added -= OnNamedObjectAdded;
			NamedObject.Removed -= OnNamedObjectRemoved;
				}

		protected virtual void OnNamedObjectAdded(INamedObject obj)
		{
			if (obj is T item)
			{
				if (Predicate?.Invoke(item) ?? true && !Contains(item))
					Add(item);
			}
		}

		protected virtual void OnNamedObjectRemoved(INamedObject obj)
		{
			if (obj is T item)
				Remove(item);
		}
	}
}
