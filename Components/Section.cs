using HACS.Core;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Linq;

namespace HACS.Components
{
	public class Section : HacsComponent, IChamber
	{
		#region Component Implementation

		[HacsConnect]
		protected virtual void Connect()
		{
			Chambers = FindAll<Chamber>(_chamberNames);
			Ports = FindAll<Port>(_portNames);
			VacuumSystem = Find<VacuumSystem>(_vacuumSystemName);
			PathToVacuum = FindAll<IValve>(_pathToVacuumValveNames);
			Isolation = FindAll<IValve>(_isolationValveNames);
			InternalValves = FindAll<IValve>(_internalValveNames);
		}

        #endregion Component Implementation

		[JsonProperty("Chambers")]
		List<string> chamberNames { get => Chambers?.Names(); set => _chamberNames = value; }
		List<string> _chamberNames;
        public List<Chamber> Chambers { get; set; }

		[JsonProperty("Ports")]
		List<string> portNames { get => Ports?.Names(); set => _portNames = value; }
		List<string> _portNames;
        public List<Port> Ports { get; set; }

		[JsonProperty("VacuumSystem")]
		string vacuumSystemName { get => VacuumSystem?.Name; set => _vacuumSystemName = value; }
		string _vacuumSystemName;
		public VacuumSystem VacuumSystem { get; set; }

		/// <summary>
		/// An ordered list of valves from the Section to its VacuumSystem manifold
		/// </summary>
		[JsonProperty("PathToVacuum")]
		List<string> pathToVacuumValveNames { get => PathToVacuum?.Names(); set => _pathToVacuumValveNames = value; }
		List<string> _pathToVacuumValveNames;
		public List<IValve> PathToVacuum { get; set; }

		/// <summary>
		/// An ordered list of valves that isolate the Section and define
		/// its volume perimeter. Also include any valves required to
		/// isolate the PathToVacuum.
		/// Often, port valves (IP, IP2, GRs, etc) should be omitted
		/// here (use the Ports list, instead). Valves listed
		/// here are always closed to isolate the section, whereas port
		/// valves are only operated explicitly as such, and otherwise
		/// can be omitted from or included in normal Section operations 
		/// by managing them in the calling code, depending on whether 
		/// any or all should be treated as part of the Section according
		/// to the needs of the caller.
		/// </summary>
		[JsonProperty("Isolation")]
		List<string> isolationValveNames { get => Isolation?.Names(); set => _isolationValveNames = value; }
		List<string> _isolationValveNames;
		public List<IValve> Isolation { get; set; }

		/// <summary>
		/// An ordered list of valves that joins the Section chambers into a single volume.
		/// </summary>
		[JsonProperty("InternalValves")]
		List<string> internalValveNames { get => InternalValves?.Names(); set => _internalValveNames = value; }
		List<string> _internalValveNames;
		public List<IValve> InternalValves { get; set; }

		/// <summary>
		/// Creates a new Section by combining two previously defined Sections.
		/// Section a's VacuumSystem and PathToVacuum are used unless a.PathToVacuum
		/// is null, in which case Section b's are used instead.
		/// </summary>
		/// <param name="a"></param>
		/// <param name="b"></param>
		/// <returns></returns>
		public static Section Combine(Section a, Section b)
		{
			// The two Sections Isolation lists must have at least one valve in common.
			// If the PathToVacuum isolation were separated, there should be exactly
			// one common isolation valve between two combinable sections.
			var common = a.Isolation.Intersect(b.Isolation).ToList();
			if (common.Count() < 1)
				return null;

			var c = new Section();
			c.Chambers = a.Chambers.Union(b.Chambers).ToList();

			if (c.Chambers.Count < 2)
				c.Name = a.Name + "_" + b.Name;
			else
				c.Name = c.Chambers.First().Name + "_" + c.Chambers.Last().Name;

			c.Ports = a.Ports.Union(b.Ports).ToList();

			if (a.PathToVacuum != null)
			{
				c.VacuumSystem = a.VacuumSystem;
				c.PathToVacuum = a.PathToVacuum;
			}
			else
			{
				c.VacuumSystem = b.VacuumSystem;
				c.PathToVacuum = b.PathToVacuum;
			}

			// may also (unnecessarily) include the other PathToVacuum isolation
			// no Isolation should ever be empty or null
			c.Isolation = new List<IValve>();
			c.Isolation = a.Isolation.Union(b.Isolation).ToList();

			c.InternalValves = new List<IValve>();
			c.InternalValves = union(a.InternalValves, b.InternalValves);

			c.InternalValves.Add(common.First());
			c.Isolation.Remove(common.First());
			c.PathToVacuum.Remove(common.First());

			return c;
		}

		// TODO consider moving to NamedObject
		static List<T> union<T>(List<T> a, List<T> b) where T : INamedObject
		{
			if (a == null)
			{
				if (b == null)
                    return new List<T>();
                else
                    return new List<T>(b);
			}
			else if (b == null)
                return new List<T>(a);
            else
                return a.Union(b).ToList();
        }

        /// <summary>
        /// This is a fair approximation.
        /// The volume of a set of joined chambers can differ slightly
        /// from the sum of the chamber volumes, due to small movements
        /// of volumes within the valves themselves.
        /// </summary>
        public double MilliLiters => CurrentVolume();
		public double CurrentVolume() => CurrentVolume(false);
		public double CurrentVolume(bool includePorts)
		{
			double ml = 0;
			Chambers.ForEach(c => ml += c.MilliLiters);
			if (includePorts)
				Ports.ForEach(p => { if (p.IsOpened) ml += p.MilliLiters; });
			return ml;
		}

		public DynamicQuantity Pressure =>
			Chambers.Find(x => x.Pressure != null) is Chamber c ? c.Pressure : default;

		public DynamicQuantity Temperature =>
			Chambers.Find(x => x.Temperature != null) is Chamber c ? c.Temperature : default;

		public RS232Valve FlowValve => 
			Chambers.Count == 1 && Chambers[0] is FlowChamber c ? c.FlowValve : default;

		public bool Dirty =>
			Chambers.Find(x => x.Dirty) is Chamber c;

		public FlowManager FlowManager =>
			Chambers.Count == 1 && Chambers[0] is FlowChamber c ? c.FlowManager : default;

		/// <summary>
		/// Closes the valves that form the the section boundary.
		/// </summary>
		public void Isolate() { Isolation?.Close(); }

		/// <summary>
		/// Opens the section's internal valves (joins the Chambers).
		/// </summary>
		public void Open() { InternalValves?.Open(); }

		/// <summary>
		/// Closes the section's internal valves (separates the Chambers).
		/// </summary>
		public void Close() { InternalValves?.Close(); }

		/// <summary>
		/// Closes the PathToVacuum, or invokes VacuumSystem.Isolate(), if PathToVacuum is empty.
		/// </summary>
		public void IsolateFromVacuum()
        {
            if (PathToVacuum != null && PathToVacuum != null && PathToVacuum.Any())
                PathToVacuum.Close();
            else
                VacuumSystem.Isolate();
        }

		/// <summary>
		/// Opens the PathToVacuum, or invokes VacuumSystem.Evacuate(), if PathToVacuum is empty.
		/// Warning: No vacuum state or pressure checking is done.
		/// </summary>
		public void JoinToVacuum()
		{
			if (PathToVacuum != null && PathToVacuum != null && PathToVacuum.Any())
				PathToVacuum.Open();
			else
				VacuumSystem.Evacuate();
		}

		/// <summary>
		/// Isolates the section, joins all internal chambers together and evacuates them.
		/// Port valves are not moved.
		/// Waits 3 seconds after evacuation commences, then returns.
		/// </summary>
		public void OpenAndEvacuate() { OpenAndEvacuate(-1); }
		/// <summary>
		/// Isolates the section, joins all internal chambers together and evacuates them.
		/// Port valves are not moved.
		/// If pressure is 0, waits until pressure_baseline is reached.
		/// If pressure &lt; 0, waits 3 seconds after evacuation commences, then returns.
		/// Otherwise, waits until the given pressure is reached.
		/// </summary>
		/// <param name="pressure">-1 is the default if no pressure is provided</param>
		public void OpenAndEvacuate(double pressure)
		{
			Isolate();
			Open();
			Evacuate(pressure);
		}

		public void Evacuate() { Evacuate(-1); }

		public void Evacuate(double pressure)
        {
			Isolate();		// required to ensure PathToVacuum is isolated
			VacuumSystem.IsolateManifold();
			PathToVacuum?.Open();
            VacuumSystem.Evacuate(pressure);
        }

		/// <summary>
		/// Internal valves are opened and section is joined to the vacuum manifold.
		/// Note: the section need not be evacuated, nor evacuating, just connected 
		/// to the vacuum manifold.
		/// </summary>
		public bool IsOpened
		{
			get
			{
				return (InternalValves == null || InternalValves.IsOpened()) && 
					(PathToVacuum == null || PathToVacuum.IsOpened());
			}
		}

		public void OpenPorts() { Ports?.ForEach(p => p.Open()); }
		public void ClosePorts() { Ports?.ForEach(p => p.Close()); }
    }
}