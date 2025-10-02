using HACS.Core;
using Newtonsoft.Json;
using System;
using System.Linq;
using System.Text;
using System.Threading;
using Utilities;

namespace HACS.Components
{
	public class DynamicQuantity : HacsComponent, IDynamicQuantity
    {
		#region Component Implementation
		#endregion Component Implementation


		public static implicit operator double(DynamicQuantity x)
        { return x?.Value ?? 0; }

		[JsonProperty]
        public double Value { get; protected set; }

		[JsonProperty]
		public string UnitSymbol { get; set; } = "";

		[JsonProperty]
		public DigitalFilter Filter { get; set; }

		[JsonProperty]
		public OperationSet Conversion { get; set; }

		/// <summary>
		///  The smallest meaningful (detectable) difference from zero.
		/// </summary>
		[JsonProperty]
		public double Sensitivity { get; set; }

		int significantDigits = 1;  // used when ResolutionIsProportional
		void setSignificantDigits() => significantDigits = 1 + Utility.PowerOfTenCeiling(1 / Resolution);

		/// <summary>
		/// The resolvable unit size (smaller Value differences are indistinguishable).
		/// </summary>
		[JsonProperty]
		public double Resolution
		{
			get => _Resolution;
			set
			{
				if (_Resolution != value)
				{
					_Resolution = value;
					if (ResolutionIsProportional)
						setSignificantDigits();
				}
			}
		}
		double _Resolution;

		/// <summary>
		/// The resolution scales with the magnitude of Value.
		/// </summary>
		[JsonProperty]
		public bool ResolutionIsProportional
        {
            get { return _ResolutionIsProportional; }
            set
            {
				if (_ResolutionIsProportional != value)
				{
					_ResolutionIsProportional = value;
					if (value)
						setSignificantDigits();
				}
            }
        }
        bool _ResolutionIsProportional = false;

		public virtual bool OverRange =>
			double.IsNaN(Value) ||
			Value == double.MaxValue ||
			Value == double.PositiveInfinity;

		public virtual bool UnderRange =>
			double.IsNaN(Value) ||
			Value == double.MinValue ||
			Value == double.NegativeInfinity ||
			Sensitivity > 0 && Value <= Sensitivity;

	[JsonProperty]
		public RateOfChange RoC { get; set; }

		[JsonProperty]
		public double Stable { get; set; }
		public bool IsStable => RoC == null ? false : Math.Abs(RoC) <= Stable;

		[JsonProperty]
		public double Falling { get; set; }
		public bool IsFalling => RoC == null ? false : RoC <= Falling;

		[JsonProperty]
		public double Rising { get; set; }
		public bool IsRising => RoC == null ? false : RoC >= Rising;

		// add additional, similar RoC conditions for VTT and IP?

		double priorValue = 0;
		public virtual double Update(double value)
		{
			if (Filter != null)
				value = Filter.Update(value);

			// abort zeroing if the filtered value changed too much
			if (Zeroing)
			{
				double toomuch = 10 * Resolution;   // Note: Resolution can be 0
				if (0 < toomuch && toomuch < Math.Abs(value - priorValue))
					Zeroing = false;
				else
				{
					zerosNeeded--;
					zero += value;
					if (zerosNeeded <= 0)
						offset(zero / zerosToAverage);
				}
			}
			priorValue = value;	// prior filtered, but not converted value

			if (Conversion != null)
				value = Conversion.Execute(value);

			if (Resolution != 0)
            {
                if (ResolutionIsProportional)
                    value = Utility.Significant(value, significantDigits);
                else
                    value = Math.Round(value / Resolution) * Resolution;
            }

            if (Math.Abs(value) <= Sensitivity)
			{
				if (value < 0)
					value = -Sensitivity;
				else
					value = Sensitivity;
			}
			RoC?.Update(value);

			Value = value;
			avgCount++;
			avgSum += value;
			StateChanged?.Invoke();
			return Value;
		}

		/// <summary>
		/// Waits until Value has remained stable for the given number of seconds.
		/// </summary>
		/// <param name="seconds"></param>
		public void WaitForStable(int seconds = 5)
		{
			Stopwatch sw = new Stopwatch();
			sw.Restart();
			while (sw.ElapsedMilliseconds < seconds * 1000 + 50)
			{
				Thread.Sleep(50);
				if (!IsStable)
					sw.Restart();
			}
		}


		double avgSum = 0;
		int avgCount = 0;
		/// <summary>
		/// Averages Value over the given time.
		/// </summary>
		/// <param name="seconds"></param>		
		public double WaitForAverage(int seconds = 30)
		{
			Stopwatch sw = new Stopwatch();
			avgCount = 0;
			avgSum = 0;
			sw.Restart();
			while (sw.ElapsedMilliseconds < seconds * 1000 + 50)
				Thread.Sleep(50);
			return avgCount < 1 ? 0 : avgSum / avgCount;
		}



		#region Zeroing

		double zero;
		static int zerosToAverage = 25;
		int zerosNeeded = 0;
		public bool Zeroing
		{
			get { return zerosNeeded > 0; }
			protected set
			{
				if (value)
				{
					zero = 0;
					zerosNeeded = zerosToAverage;
				}
				else
					zerosNeeded = 0;
			}
		}

		public void ZeroNow()
		{ if (!Zeroing) Zeroing = true; }

		void offset(double offset)
		{
			var firstOp = Conversion?.Operations?.FirstOrDefault();
			while (firstOp is OperationSet os)
				firstOp = os?.Operations?.FirstOrDefault();

			bool insert = false;
			if (firstOp is Arithmetic firstArithmetic)
			{
				if (firstArithmetic.Operator == Arithmetic.Operators.Subtract)
					firstArithmetic.Operand = offset;
				else if (firstArithmetic.Operator == Arithmetic.Operators.Add)
					firstArithmetic.Operand = -offset;
				else
					insert = true;
			}
			else
				insert = true;

			// TODO if offset is negative don't we need to do something else here?
			if (insert)
				Conversion.Operations.Insert(0, new Arithmetic("x-" + offset.ToString()));
		}

		#endregion Zeroing

		public override string ToString()
		{
			var sb = new StringBuilder($"{Name}: {Value}");
			if (!string.IsNullOrEmpty(UnitSymbol))
				sb.Append($" {UnitSymbol}");
			if (RoC != null)
			{
				var RoCFormat = "0.0";
				if (!ResolutionIsProportional)
				{
					var res = Resolution.ToString();
					var dot = res.IndexOf('.');
					var sb2 = new StringBuilder("0000000000".Substring(0, res.Length+1));
					if (dot > 0) sb2[dot] = '.';
					RoCFormat = sb2.ToString();
				}
				var RoCString = RoC.Value.ToString(RoCFormat);

				sb.Append(Utility.IndentLines($"\r\n{RoCString}"));
				if (!string.IsNullOrEmpty(UnitSymbol))
					sb.Append($" {UnitSymbol}/s");
				else
					sb.Append($" units/s");
			}
			return sb.ToString();
		}
	}
}
