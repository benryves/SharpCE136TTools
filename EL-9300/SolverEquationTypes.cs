using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Sharp.EL9300 {

	public enum SolverEquationMode : byte {
		OneLineEditor = 0x00,
		EquationEditor = 0x01,
	}

	public class SolverEquationVariable {

		private string name;
		public string Name {
			get => name;
			set {
				if (value.Length < 1 || value.Length > 16 || Encoding.ASCII.GetString(Encoding.ASCII.GetBytes(value)) != value) {
					throw new ArgumentException();
				} else {
					name = value;
				}
			}
		}

		public SolverEquationMode Mode {
			get; set;
		}

		private byte[] equation = new byte[] { 0xFF };
		public byte[] Equation {
			get {
				var value = new byte[equation.Length];
				Array.Copy(equation, value, equation.Length);
				return value;
			}
			set {
				if (value.Length < 1) {
					throw new ArgumentException();
				} else {
					equation = new byte[value.Length];
					Array.Copy(value, equation, value.Length);
				}
			}
		}

		public SolverEquationVariable(string name, SolverEquationMode mode, byte[] equation) {
			Name = name;
			Mode = mode;
			Equation = equation;
		}

		public SolverEquationVariable(LinkTransfer transfer) {

			if (transfer.Head[0] != 3 || transfer.Head[1] != 0) throw new InvalidDataException("File is not an EL-9300 solver equation.");

			var stream = new MemoryStream(transfer.Body);
			var reader = new BinaryReader(stream);

			var variableSize = reader.ReadUInt16();

			if (reader.ReadByte() != 0) throw new InvalidDataException();
			reader.ReadUInt16(); // Previous variable size
			if (reader.ReadByte() != 0) throw new InvalidDataException();

			// End of file?
			if (variableSize == 0) throw new InvalidDataException();

			if (reader.ReadByte() != 0) throw new InvalidDataException();


			if (reader.ReadByte() != 0x09) throw new InvalidDataException();
			if (reader.ReadByte() != 0x00) throw new InvalidDataException();

			var equationName = reader.ReadBytes(16);
			var equationMode = (SolverEquationMode)reader.ReadByte();
			var equationSize = reader.ReadUInt16(); // Total size of equation including all preceding headers, up to first variable value

			if (reader.ReadByte() != 0x00) throw new InvalidDataException();
			if (reader.ReadUInt16() != variableSize) throw new InvalidDataException();
			if (reader.ReadByte() != 0x00) throw new InvalidDataException();

			var equation = reader.ReadBytes(equationSize - 34); // 34 bytes covers all preceding headers and the two bytes below

			if (reader.ReadByte() != 0x00) throw new InvalidDataException();
			if (reader.ReadByte() != equation.Length) throw new InvalidDataException();

			while (((reader.ReadUInt16()) & 0xFF) > 0) { // Only LSB seems to be set, MSB is often 0xFF
				var variableNameLength = reader.ReadByte();

				if (variableNameLength > 0) {
					// First is the variable's value
					var variableValue = RealNumber.FromBytes(reader.ReadBytes(RealNumber.SizeInBytes));
					RealNumber.FromBytes(reader.ReadBytes(RealNumber.SizeInBytes)); // Imaginary component?
					// Then is the variable's name
					var variableName = reader.ReadBytes(variableNameLength);
					// Just print to the debug console for now
					Debug.WriteLine(string.Format("{0} = {1}", Symbols.FromPlainText(Tokeniser.GetString(variableName)), variableValue));
				}
			}

			// Populate the variable
			Mode = equationMode;
			Name = Encoding.ASCII.GetString(equationName, 0, 16).TrimEnd('\0');
			Equation = equation;

		}

		public LinkTransfer ToLinkTransfer() {

			// Build up the variable data block
			var variableData = GetVariableDataBlock();

			var body = new byte[0x20 + equation.Length + 2 + variableData.Length];

			// Total size
			body[0x00] = (byte)(body.Length >> 0);
			body[0x01] = (byte)(body.Length >> 8);

			// ID byte?
			body[0x07] = 0x09;

			// Name
			var equationName = Encoding.ASCII.GetBytes(Name);
			Array.Copy(equationName, 0, body, 0x09, Math.Min(16, equationName.Length));

			// Type
			body[0x19] = (byte)Mode;

			// Equation size
			body[0x1A] = (byte)((body.Length - variableData.Length) >> 0);
			body[0x1B] = (byte)((body.Length - variableData.Length) >> 8);

			// Total size (again)
			body[0x1D] = (byte)(body.Length >> 0);
			body[0x1E] = (byte)(body.Length >> 8);

			// Equation
			Array.Copy(equation, 0, body, 0x20, equation.Length);
			body[0x20 + equation.Length + 1] = checked((byte)equation.Length);

			// Variable data
			Array.Copy(variableData, 0, body, 0x20 + equation.Length + 2, variableData.Length);

			// Generate the head
			var bodySize = checked((ushort)body.Length);
			var head = new byte[] {
				0x03, 0x00, 0x00,
				(byte)(bodySize >> 0),(byte)(bodySize >> 8),
			};
			Array.Resize(ref head, 32);

			return new LinkTransfer(head, body);
		}

		static bool ListContains(IEnumerable<byte[]> list, byte[] item) {
			foreach (var existing in list) {
				if (existing.Length != item.Length) continue;
				var identical = true;
				for (int i = 0; i < item.Length; ++i) {
					if (existing[i] != item[i]) {
						identical = false;
						break;
					}
				}
				if (identical) return true;
			}
			return false;
		}

		static void FlushVariableName(List<byte[]> variableNames, List<byte> variableName) {
			if (variableName.Count > 0) {
				var variableNameArray = variableName.ToArray();
				if (!ListContains(variableNames, variableNameArray)) {
					variableNames.Add(variableNameArray);
				}
				variableName.Clear();
			}
		}

		static List<byte[]> GetVariableNamesFromEquation(byte[] equation) {
			var variableNames = new List<byte[]>(4);
			var longName = new List<byte>(12);
			foreach (var token in equation) {
				if ((token >= 0x10 && token <= 0x19) || (token >= 0x61 && token <= 0x7A)) { // Lowercase numbers and letters
					if (longName.Count < 12) longName.Add(token);
				} else if ((token >= 0x41 && token <= 0x5A) || token == 0x5C) { // Uppercase letters and theta
					FlushVariableName(variableNames, longName);
					longName.Add(token);
					FlushVariableName(variableNames, longName);
				} else { // Any other character
					FlushVariableName(variableNames, longName);
				}
			}
			// Flush any remaining variable name
			FlushVariableName(variableNames, longName);
			return variableNames;
		}

		byte[] GetVariableDataBlock() {
			var variableDataBlock = new List<byte>(32);
			foreach (var variableName in GetVariableNamesFromEquation(Equation)) {
				var variableLength = checked((ushort)(2 + 1 + RealNumber.SizeInBytes * 2 + variableName.Length));
				variableDataBlock.Add((byte)(variableLength >> 0));
				variableDataBlock.Add((byte)(variableLength >> 8));
				variableDataBlock.Add(checked((byte)variableName.Length));
				variableDataBlock.AddRange(RealNumber.Zero.GetBytes());
				variableDataBlock.AddRange(RealNumber.Zero.GetBytes());
				variableDataBlock.AddRange(variableName);
			}
			variableDataBlock.Add(0x00);
			variableDataBlock.Add(0xFF);
			return variableDataBlock.ToArray();
		}
	}
}
