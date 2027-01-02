using System;
using System.IO;
using System.Windows.Forms;

namespace Sharp.EL9300 {
	public partial class SolverEquationEditor : Form, IEditorForm, ITokenInsertable {
		public SolverEquationEditor() {
			InitializeComponent();
			Dirty = false;
			UpdateText();
		}

		#region Equation Properties

		public string EquationName {
			get => equationNameTextBox.Text;
			set => equationNameTextBox.Text = value;
		}

		public byte[] Equation {
			get => equationEditor.Equation;
			set => equationEditor.Equation = value;
		}

		#endregion

		#region IEditorForm

		void UpdateText() {
			string text = "Untitled";
			if (!string.IsNullOrEmpty(FileName)) {
				text = Path.GetFileName(FileName);
			}
			if (Dirty) text += "*";
			if (Text != text) Text = text;
		}

		string fileName;
		public string FileName { get => fileName; set { fileName = value; UpdateText(); } }

		bool dirty;
		public bool Dirty { get => dirty; set { dirty = value; UpdateText(); } }

		public string FileDialogFilter => "EL-9300 Solver Equation (*.g1e)|*.g1e";
		public string FileDialogFileName => EquationName;

		public LinkTransfer Save() {
			var solverEquation = new SolverEquationVariable(EquationName, SolverEquationMode.EquationEditor, Equation);
			return solverEquation.ToLinkTransfer();
		}

		public void Open(LinkTransfer transfer) {
			var solverEquationFile = new SolverEquationVariable(transfer);
			EquationName = solverEquationFile.Name;
			Equation = solverEquationFile.Equation;
		}

		#endregion

		#region ITokenInsertable

		public bool InsertToken(byte token) {
			if (CanInsertToken(token) && equationEditor.InsertToken(token)) {
				equationEditor.Focus();
				return true;
			} else {
				return false;
			}
		}

		public bool CanInsertToken(byte token) {
			return Tokeniser.CanUseTokenInSolver(token);
		}

		#endregion

		#region Editing

		private void EquationNameTextBox_TextChanged(object sender, EventArgs e) {
			Dirty = true;
		}

		#endregion

		Form statusForm = null;
		Label statusLabel = null;

		private void UpdateStatus() {
			if (statusLabel != null) {
				var equationString = "";
				var equationBytes = equationEditor.Equation;
				var equationSelection = equationEditor.SelectionStart;
				for (int i = 0; i < equationBytes.Length; ++i) {
					if (i == equationSelection) {
						equationString += "|";
					} else {
						equationString += ".";
					}
					equationString += equationBytes[i].ToString("X2");
				}
				statusLabel.Text = equationString + ".";
			}
		}

		private void EquationEditor_SelectionChanged(object sender, EventArgs e) {
			UpdateStatus();
		}

		private void EquationEditor_EquationChanged(object sender, EventArgs e) {
			UpdateStatus();
		}

		private void EquationEditor_DoubleClick(object sender, EventArgs e) {
			if (statusForm == null) {
				statusForm = new Form();
				typeof(Form).GetMethod("SetStyle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(statusForm, new object[] { ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true });
			}
			if (statusLabel == null) {
				statusLabel = new Label {
					Dock = DockStyle.Fill,
					Font = equationEditor.Font
				};
				statusForm.Controls.Add(statusLabel);
			}
			statusForm.MdiParent = this.MdiParent;
			statusForm.Show();
			UpdateStatus();
		}
	}
}
