using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace HACS.Core
{
	public interface INamedObject
	{
		/// <summary>
		/// The searchable name of an object. Each instance of a class should have a unique name.
		/// Only the first of multiple NamedObjects with the same name is cataloged.
		/// </summary>
		string Name { get; set; }
	}

	public interface IHacsComponent : INamedObject
	{
		/// <summary>
		/// Whether the Connect stage of the HacsComponent life-cycle has been completed for this device.
		/// </summary>
		bool Connected { get; }

		/// <summary>
		/// Whether the Initialize stage of the HacsComponent life-cycle has been completed for this device.
		/// </summary>
		bool Initialized { get; }

		// These property names are likely to have a more valuable, different natural meaning
		// in the context of the derived class. How to handle this?
		//bool Started { get; }     
		//bool Stopped { get; }

		/// <summary>
		/// Occurs when the device state changes.
		/// </summary>
		Action StateChanged { get; set; }
	}

	public interface IHacsUI
	{
		void Close();
	}

}
