using System;
using System.Globalization;

namespace Sharp.EL9300 {
	public struct ComplexNumber : IFormattable {

		public const int SizeInBytes = RealNumber.SizeInBytes * 2;

		public RealNumber RealPart { get; private set; }
		public RealNumber ImaginaryPart { get; private set; }

		public bool IsComplex {
			get => RealPart.IsComplex;
		}

		public bool IsZero {
			get => RealPart.IsZero && (!RealPart.IsComplex || ImaginaryPart.IsZero);
		}

		public ComplexNumber(RealNumber realPart, RealNumber imaginaryPart) {
			if (imaginaryPart.IsZero) {
				realPart.Flags &= ~RealNumberFlags.Complex;
			} else {
				realPart.Flags |= RealNumberFlags.Complex;
			}
			imaginaryPart.Flags &= ~RealNumberFlags.Complex;

			RealPart = realPart;
			ImaginaryPart = imaginaryPart;
		}

		public static ComplexNumber FromBytes(byte[] bytes, int offset) {
			return new ComplexNumber(RealNumber.FromBytes(bytes, offset + 0), RealNumber.FromBytes(bytes, offset + RealNumber.SizeInBytes));
		}

		public static ComplexNumber FromBytes(byte[] bytes) {
			return FromBytes(bytes, 0);
		}

		public static ComplexNumber Zero {
			get => new ComplexNumber(RealNumber.Zero, RealNumber.Zero);
		}

		public int GetBytes(byte[] bytes, int offset) {
			int size = RealPart.GetBytes(bytes, offset + 0);
			return size + ImaginaryPart.GetBytes(bytes, offset + size);
		}

		public int GetBytes(byte[] bytes) {
			return GetBytes(bytes, 0);
		}

		public byte[] GetBytes() {
			var result = new byte[SizeInBytes];
			GetBytes(result);
			return result;
		}

		public string ToString(string format, IFormatProvider formatProvider) {
			if (IsZero) {
				// 0
				return "0";
			} else if (!RealPart.IsZero && (!IsComplex || ImaginaryPart.IsZero)) {
				// <real>
				return RealPart.ToString(format, formatProvider);
			} else if (RealPart.IsZero && !ImaginaryPart.IsZero) {
				// <imaginary>
				if (ImaginaryPart.IsPlusOrMinusOne) {
					return ImaginaryPart.IsNegative ? "-i" : "i";
				} else {
					return ImaginaryPart.ToString(format, formatProvider) +  "i";
				}
			} else {
				// <real>+<imaginary>
				var result = RealPart.ToString(format, formatProvider);
				if (ImaginaryPart.IsPlusOrMinusOne) {
					result += ImaginaryPart.IsNegative ? "-i" : "+i";
				} else {
					result += (ImaginaryPart.IsNegative ? "" : "+") + ImaginaryPart.ToString(format, formatProvider) + "i";
				}
				return result;
			}
		}

		public override string ToString() {
			return ToString(null, CultureInfo.InvariantCulture);
		}

		public static implicit operator ComplexNumber(RealNumber number) {
			return new ComplexNumber(number, RealNumber.Zero);
		}

		public static ComplexNumber Parse(string s) {

			// Quick check for null/empty value
			if (s == null) throw new ArgumentNullException();

			// Clean up string before parsing
			s = s.Replace(",", "").Replace(" ", "").Trim();

			// If there's a complex part, then the string will end in 'i'
			if (s.Length > 0 && s[s.Length - 1] == 'i') {
				// Where does the complex component end?
				var complexStart = s.Length - 1;
				if (complexStart > 0) {
					var complexPart = s[--complexStart];
					if (complexPart == '.' || (complexPart >= '0' && complexPart <= '9')) {
						// Ni
						while (complexStart > 0) {
							complexPart = s[--complexStart];
							if (!(complexPart == '.' || (complexPart >= '0' && complexPart <= '9'))) break;
						}
						if ((complexPart == 'E' || complexPart == 'e') || (complexStart > 0 && (complexPart == '+' || complexPart == '-') && (s[complexStart - 1] == 'E' || s[complexStart - 1] == 'e'))) {
							// NeNi
							if (complexStart > 0 && (complexPart == '+' || complexPart == '-')) {
								--complexStart;
							}
							while (complexStart > 0) {
								complexPart = s[--complexStart];
								if (!(complexPart == '.' || (complexPart >= '0' && complexPart <= '9'))) break;
							}
						}
					}
				}
				// Split the two strings
				var realString = s.Substring(0, complexStart).Trim();
				var imaginaryString = s.Substring(complexStart, s.Length - complexStart - 1).Trim();
				// Handle simple "+i", "i" and "-i" cases
				switch (imaginaryString) {
					case "":
					case "+":
						imaginaryString = "+1";
						break;
					case "-":
						imaginaryString = "-1";
						break;
				}
				// Parse the two parts and return
				if (realString.Length == 0) {
					return new ComplexNumber(RealNumber.Zero, RealNumber.Parse(imaginaryString));
				} else {
					return new ComplexNumber(RealNumber.Parse(realString), RealNumber.Parse(imaginaryString));
				}
			} else {
				// No complex component, so just parse as a real number
				return RealNumber.Parse(s);
			}

		}

		public static bool TryParse(string s, out ComplexNumber result) {
			try {
				result = Parse(s);
				return true;
			} catch {
				result = default;
				return false;
			}
		}

	}
}
