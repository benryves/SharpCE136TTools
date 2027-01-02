using Sharp.CE136T;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Windows.Forms;
using System.Xml;

namespace Sharp.EL9300 {
	public partial class Main : Form {

		#region Startup

		public Main() {
			InitializeComponent();
		}

		public Main(string[] args) : this() {
			OpenFiles(args);
			PopulateFunctionsMenu();
		}

		private void Main_Shown(object sender, System.EventArgs e) {
			// By default, open the serial port specified in the settings.
			SwitchOnInterface();
		}

		#endregion

		#region Shutdown

		private void ExitToolStripMenuItem_Click(object sender, EventArgs e) {
			Close();
		}

		private void Main_FormClosed(object sender, FormClosedEventArgs e) {
			// Close the serial port and save our settings.
			SwitchOffInterface();
			Properties.Settings.Default.Save();
		}

		#endregion

		#region Interface enabling/disabling

		PaBusStream paBusStream;
		BinaryReader paBusReader;
		BinaryWriter paBusWriter;

		/// <summary>
		/// Switch on the virtual printer/cassette interface using the serial port name stored in the settings.
		/// </summary>
		/// <returns><c>true</c> if the interface was switched on successfully, <c>false</c> otherwise.</returns>
		private bool SwitchOnInterface() {
			return SwitchOnInterface(Properties.Settings.Default.SerialPort);
		}

		/// <summary>
		/// Switch on the virtual printer/cassette interface using a specific serial port name.
		/// </summary>
		/// <param name="serialPortName">The name of the serial port to use.</param>
		/// <returns><c>true</c> if the interface was switched on successfully, <c>false</c> otherwise.</returns>
		private bool SwitchOnInterface(string serialPortName) {
			// Ensure the status is appropriate set to start with.
			UpdateStatus();
			if (backgroundWorker.IsBusy) {
				// Background worker is still running...
				return false;
			} else if (Array.FindIndex(SerialPort.GetPortNames(), portName => portName == serialPortName) < 0) {
				// We haven't selected a valid serial port yet.
				MessageBox.Show(this, "Please select a serial port from the options menu.", Application.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
				return false;
			}

			try {
				// Open the stream and connect a reader and writer to it.
				paBusStream = new PaBusStream(serialPortName);
				paBusReader = new BinaryReader(paBusStream);
				paBusWriter = new BinaryWriter(paBusStream);
			} catch (Exception ex) {
				// There is a serial port in the settings, but it couldn't be selected.
				UpdateStatus();
				MessageBox.Show(this, string.Format("Could not use serial port '{0}': {1}", serialPortName, ex.Message), Application.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
				return false;
			}
			// All good!
			UpdateStatus();
			return true;
		}

		/// <summary>
		/// Switch off the virtual printer/cassette interface.
		/// </summary>
		private void SwitchOffInterface() {
			if (backgroundWorker.IsBusy) backgroundWorker.CancelAsync();
			paBusStream?.Close();
			paBusStream?.Dispose();
			UpdateStatus();
			paBusStream = null;
			paBusReader = null;
			paBusWriter = null;
		}

		/// <summary>
		/// Check if the virtual printer/cassette interface is currently switched on or not.
		/// </summary>
		/// <returns><c>true</c> if it's switched on, <c>false</c> otherwise.</returns>
		private bool InterfaceIsOn() {
			return PaBus.IsOpen();
		}

		/// <summary>
		/// Toggle whether the interface is currently switched on or not.
		/// </summary>
		private void ToggleInterface() {
			if (InterfaceIsOn()) {
				SwitchOffInterface();
			} else {
				SwitchOnInterface();
			}
		}

		#endregion

		#region Options menu

		private void OptionsToolStripMenuItem_DropDownOpening(object sender, EventArgs e) {
			// Populate the list of serial ports.
			serialPortToolStripMenuItem.DropDownItems.Clear();
			serialPortToolStripMenuItem.Enabled = false;
			foreach (var portName in SerialPort.GetPortNames()) {
				var serialPortMenuItem = new ToolStripMenuItem(portName) {
					Tag = portName,
					Checked = portName == Properties.Settings.Default.SerialPort,
				};
				serialPortToolStripMenuItem.DropDownItems.Add(serialPortMenuItem);
				serialPortMenuItem.Click += SerialPortMenuItem_Click;
			}
			serialPortToolStripMenuItem.Enabled = serialPortToolStripMenuItem.DropDownItems.Count > 0;
			// Mark whether the port is currently open or not.
			enableEL9300InterfaceToolStripMenuItem.Checked = PaBus.IsOpen();
		}

		private void SerialPortMenuItem_Click(object sender, EventArgs e) {
			// Switch to the new serial port.
			if (sender is ToolStripMenuItem serialPortMenuItem && serialPortMenuItem.Tag is string serialPortName) {
				if (InterfaceIsOn() && !backgroundWorker.CancellationPending) {
					backgroundWorker.CancelAsync();
					while (backgroundWorker.IsBusy) {
						Application.DoEvents();
					}
				}
				if (SwitchOnInterface(serialPortName)) {
					Properties.Settings.Default.SerialPort = serialPortName;
				} else {
					MessageBox.Show(this, string.Format("Could not use serial port '{0}'.", serialPortName), Application.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
				}
			}
		}

		private void EnableEL9300InterfaceToolStripMenuItem_Click(object sender, EventArgs e) {
			// If we're open, close; if we're close, open.
			ToggleInterface();
		}

		#endregion

		#region Functions menu

		void PopulateFunctionsMenu() {
			var functionsXml = new XmlDocument();
			functionsXml.LoadXml(Properties.Resources.Menus);
			PopulateFunctionsMenu(functionsToolStripMenuItem, functionsXml.DocumentElement);
		}

		void PopulateFunctionsMenu(ToolStripMenuItem menu, XmlNode node) {
			foreach (XmlNode childNode in node.ChildNodes) {
				switch (childNode.Name) {
					case "menu":
						var menuItem = new ToolStripMenuItem(childNode.Attributes["name"].Value);
						menu.DropDownItems.Add(menuItem);
						PopulateFunctionsMenu(menuItem, childNode);
						break;
					case "item":
						var itemItem = new ToolStripMenuItem(Symbols.FromPlainText(childNode.InnerText)) {
							Tag = byte.Parse(childNode.Attributes["token"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)
						};
						itemItem.Click += FunctionItem_Click;
						menu.DropDownItems.Add(itemItem);
						break;
				}
			}
		}

		int UpdateFunctionMenuVisibility(ToolStripMenuItem menu) {
			var enabledItemCount = 0;
			foreach (ToolStripMenuItem childItem  in menu.DropDownItems) {
				if (childItem.Tag is byte token) {
					if (ActiveMdiChild is ITokenInsertable tokenInsertable && tokenInsertable.CanInsertToken(token)) {
						childItem.Visible = true;
						++enabledItemCount;
					} else {
						childItem.Visible = false;
					}
				} else if (childItem.DropDownItems.Count > 0) {
					var enabledSubItems = UpdateFunctionMenuVisibility(childItem);
					if (enabledSubItems > 0) {
						childItem.Visible = true;
						++enabledItemCount;
					} else {
						childItem.Visible = false;
					}
				}
			}
			return enabledItemCount;
		}

		void ResetFunctionMenuVisibility(ToolStripMenuItem menu) {
			foreach (ToolStripMenuItem childItem in menu.DropDownItems) {
				childItem.Visible = true;
				if (childItem.HasDropDownItems) {
					ResetFunctionMenuVisibility(childItem);
				}
			}
		}

		private void FunctionMenu_DropDownOpening(object sender, EventArgs e) {
			if (sender is ToolStripMenuItem menuItem) {
				UpdateFunctionMenuVisibility(menuItem);
			}
		}

		private void FunctionMenu_DropDownClosed(object sender, EventArgs e) {
			if (sender is ToolStripMenuItem menuItem) {
				ResetFunctionMenuVisibility(menuItem);
			}
		}

		private void FunctionItem_Click(object sender, EventArgs e) {
			if (sender is ToolStripMenuItem menuItem && menuItem.Tag is byte token && ActiveMdiChild is ITokenInsertable tokenInsertable) {
				tokenInsertable.InsertToken(token);
			}
		}

		#endregion

		#region Status

		private bool isReceiving = false;
		private bool isSending = false;

		private void UpdateStatus() {
			if (!PaBus.IsOpen()) {
				statusLabel.Text = "Disconnected";
				statusLabel.Image = Properties.Resources.IconDisconnect;
			} else if (isReceiving) {
				statusLabel.Text = "Receiving";
				statusLabel.Image = Properties.Resources.IconReceive;
			} else if (isSending) {
				statusLabel.Text = "Sending";
				statusLabel.Image = Properties.Resources.IconSend;
			} else {
				statusLabel.Text = "Ready";
				statusLabel.Image = Properties.Resources.IconConnect;
			}
		}

		#endregion

		#region File dialogs

		private string GetFileDialogFilter(bool showAll, string matchingFilename) {
			// Set up the save/open dialog filters
			var allFilterExtensions = new List<string>();
			var filterWithExtensions = new List<string>();
			foreach (var filter in new[] {
				"Program (*.g1p;*.gap)",
				"Matrix (*.g1m;*.gam)",
				"Data (*.g1l;*.gal)",
				"Solver Equation (*.g1e;*.gae)",
				"Graph Equation (*.g1y;*.gay)",
				"Backup (*.gcb)",
			}) {
				var description = filter.Split('(')[0].TrimEnd();
				var extensions = filter.Split('(')[1].TrimEnd(')');
				allFilterExtensions.Add(extensions);
				if (matchingFilename != null) {
					bool matchesFilename = false;
					foreach (var extension in extensions.Split(';')) {
						if ("*" + Path.GetExtension(matchingFilename).ToLowerInvariant() == extension.ToLowerInvariant()) {
							extensions = extension;
							matchesFilename = true;
							break;
						}
					}
					if (!matchesFilename) continue;
				}
				filterWithExtensions.Add("EL-9300 " + description + "|" + extensions);
			}
			var fullFilter = string.Join("|", filterWithExtensions.ToArray());
			if (showAll) {
				fullFilter = "All EL-9300 Files|" + string.Join(";", allFilterExtensions.ToArray()) + "|" + fullFilter;
			}
			return fullFilter;
		}

		#endregion

		#region Protocol handler

		const ushort CalculatorDeviceID = 0x00C0;
		const int ProgressStepBytes = 64;

		private bool LinkQueryDevice() {
			if (!PaBus.Write(0xA5)) return false;
			try {
				return paBusReader.ReadUInt16() == CalculatorDeviceID;
			} catch {
				return false;
			}
		}

		private bool LinkReportDevice() {
			if (!PaBus.Read(out byte command)) return false;
			if (command != 0xA5) return false;
			try {
				paBusWriter.Write(CalculatorDeviceID);
				return true;
			} catch {
				return false;
			}
		}

		private byte[] LinkReadPacket(int size, int progressStep, Action<int> progressCallback) {
			// Read the packet
			var packet = new byte[size];
			for (int offset = 0; offset < size; ) {
				progressCallback?.Invoke(offset);
				int read = paBusStream.Read(packet, offset, Math.Min(size - offset, progressStep));
				if (read > 0) {
					offset += read;
					progressCallback?.Invoke(offset);
				} else {
					throw new TimeoutException("Could not read data.");
				}
			}
			progressCallback?.Invoke(size);

			// Read the checksum
			var checksum = paBusReader.ReadUInt16();

			// Validate the checksum
			for (int i = 0; i < packet.Length; ++i) {
				checksum -= packet[i];
			}
			if (checksum != 0) throw new InvalidDataException("Checksum mismatch.");
			return packet;
		}

		private byte[] LinkReadPacket(int size) {
			return LinkReadPacket(size, size, null);
		}

		private void LinkWritePacket(byte[] packet, int progressStep, Action<int> progressCallback) {
			
			// Write the packet data
			for (int offset = 0; offset < packet.Length; offset += progressStep) {
				progressCallback?.Invoke(offset);
				int written = Math.Min(packet.Length - offset, progressStep);
				paBusStream.Write(packet, offset, written);
			}
			progressCallback?.Invoke(packet.Length);

			// Write the checksum
			ushort checksum = 0;
			for (int i = 0; i < packet.Length; ++i) {
				checksum += packet[i];
			}
			paBusWriter.Write(checksum);
		}

		private void LinkWritePacket(byte[] packet) {
			LinkWritePacket(packet, packet.Length, null);
		}

		private void BackgroundWorker_DoWork(object sender, DoWorkEventArgs e) {
			// Ensure we know who's working
			var worker = (BackgroundWorker)sender;

			// What's being transferred?
			LinkTransfer linkTransfer = e.Argument as LinkTransfer;
			if (e.Argument != null) {
				isSending = true;
				isReceiving = false;
			} else {
				isReceiving = true;
				isSending = false;
			}

			Invoke((MethodInvoker)UpdateStatus);

			// Start from -1
			worker.ReportProgress(-1);

			// Handle sending
			if (isSending) {

				// Synchronise
				Debug.Write("Waiting to send...");
				while (!LinkQueryDevice()) {
					if (worker.CancellationPending) {
						Debug.WriteLine("Cancelled");
						return;
					}
					Debug.Write(".");
				}
				Debug.WriteLine("OK");
				paBusStream.Flush();

				// Send device ID
				Debug.Write("Reporting device ID...");
				while (!LinkReportDevice()) {
					if (worker.CancellationPending) {
						Debug.WriteLine("Cancelled");
						return;
					}
					Debug.Write(".");
				}
				Debug.WriteLine("OK");

				// Write the head packet
				Debug.Write("Writing head packet...");
				LinkWritePacket(linkTransfer.Head);
				paBusStream.ReadAcknowledgement();
				Debug.WriteLine("OK");

				// Re-synchronise
				Debug.Write("Waiting to send...");
				while (!LinkQueryDevice()) {
					if (worker.CancellationPending) {
						Debug.WriteLine("Cancelled");
						return;
					}
					Debug.Write(".");
				}
				Debug.WriteLine("OK");

				Debug.Write("Writing body packet...");
				LinkWritePacket(linkTransfer.Body, ProgressStepBytes, p => {
					if (linkTransfer.Body.Length > 0) {
						worker.ReportProgress(p * 100 / linkTransfer.Body.Length);
					}
				});
				paBusStream.ReadAcknowledgement();
				paBusStream.Flush();
				Debug.WriteLine("OK");
			}

			// Handle receiving
			if (isReceiving) {

				// Synchronise
				Debug.Write("Waiting to receive...");
				for (; ; ) {
					// Try to respond to a device request
					while (!LinkReportDevice()) {
						if (worker.CancellationPending) {
							Debug.WriteLine("Cancelled");
							return;
						}
						Debug.Write(".");
					}
					// Request the sender's device
					if (LinkQueryDevice()) break;
				}
				Debug.WriteLine("OK");
				paBusStream.Flush();

				// Ready to start reading
				worker.ReportProgress(0);

				// Read the head packet
				Debug.Write("Reading head packet...");
				var headPacket = LinkReadPacket(32);
				paBusStream.WriteAcknowledgement();
				paBusStream.Flush();
				Debug.WriteLine("OK");

				// Re-synchronise
				Debug.Write("Waiting for body packet...");
				if (!LinkReportDevice()) {
					Debug.WriteLine("Failed");
					throw new InvalidDataException("Could not get data for variable.");
				} else {
					paBusStream.Flush();
					Debug.WriteLine("OK");
				}

				Debug.Write("Reading body packet...");
				int bodySize = headPacket[3] + (headPacket[4] << 8);
				var bodyPacket = LinkReadPacket(bodySize, ProgressStepBytes, p => {
					if (bodySize > 0) {
						worker.ReportProgress(p * 100 / bodySize);
					}
				});
				paBusStream.WriteAcknowledgement();
				paBusStream.Flush();
				Debug.WriteLine("OK");

				// Return the transfer
				e.Result = new LinkTransfer(headPacket, bodyPacket);
			}

		}

		private ProgressDialog progressDialog;

		private void BackgroundWorker_ProgressChanged(object sender, ProgressChangedEventArgs e) {
			var showProgressDialog = false;
			if (progressDialog == null) {
				progressDialog = new ProgressDialog();
				progressDialog.FormClosing += ProgressDialog_FormClosing;
				showProgressDialog = true;
			}
			if (e.ProgressPercentage < 0) {
				if (isReceiving) progressDialog.Text = "Waiting to Receive...";
				if (isSending) progressDialog.Text = "Waiting to Send...";
				progressDialog.Style = ProgressBarStyle.Marquee;
			} else if (e.ProgressPercentage <= 100) {
				if (isReceiving) progressDialog.Text = "Receiving";
				if (isSending) progressDialog.Text = "Sending";
				progressDialog.Style = ProgressBarStyle.Continuous;
				progressDialog.Value = e.ProgressPercentage;
			}
			if (showProgressDialog) {
				progressDialog.ShowDialog(this);
			}
		}

		private void ProgressDialog_FormClosing(object sender, FormClosingEventArgs e) {
			if (backgroundWorker.IsBusy) {
				backgroundWorker.CancelAsync();
				e.Cancel = true;
			}
		}

		private void BackgroundWorker_RunWorkerCompleted(object sender, RunWorkerCompletedEventArgs e) {
			// Can't do much if we've been disposed.
			if (IsDisposed) return;

			// Clean up the progress dialog
			if (progressDialog != null) {
				progressDialog.FormClosing -= ProgressDialog_FormClosing;
				progressDialog.Close();
				progressDialog.Dispose();
				progressDialog = null;
			}

			// Switch the interface off.
			SwitchOffInterface();
			// Update the status.
			isSending = isReceiving = false;
			Invoke(new MethodInvoker(UpdateStatus));
			// Was it intentionally cancelled?
			if (e.Cancelled) return;
			// No, so there was some sort of problem.
			if (e.Error != null) {
				MessageBox.Show(e.Error.Message, Application.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
			}

			// Is there a file to save?
			if (e.Result is LinkTransfer linkTransfer) {
				var saved = false;
				saveFileDialog.Filter = GetFileDialogFilter(false, linkTransfer.GetFileName());
				saveFileDialog.FileName = linkTransfer.GetFileName();
				while (!saved && saveFileDialog.ShowDialog(this) == DialogResult.OK) {
					try {
						linkTransfer.Save(saveFileDialog.FileName);
						saved = true;
					} catch (Exception ex) {
						MessageBox.Show("Could not save the file: " + ex.Message, Application.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
					}
				}
			}

			// Start the background worker again.
			SwitchOnInterface();
		}


		private void LinkToolStripMenuItem_DropDownOpening(object sender, EventArgs e) {
			sendToolStripMenuItem.Enabled = receiveToolStripMenuItem.Enabled = InterfaceIsOn();
		}

		private void SendToolStripMenuItem_Click(object sender, EventArgs e) {
			if (backgroundWorker.IsBusy || !InterfaceIsOn()) return;
			// Try to get the variable to transfer
			openFileDialog.Filter = GetFileDialogFilter(true, null);
			LinkTransfer linkTransfer = null;
			while (linkTransfer == null && openFileDialog.ShowDialog(this) == DialogResult.OK) {
				try {
					linkTransfer = new LinkTransfer(openFileDialog.FileName);
				} catch (Exception ex) {
					MessageBox.Show("Could not load the file: " + ex.Message, Application.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
				}
			}
			// If we have something to send, kick off the background worker
			if (linkTransfer != null) {
				backgroundWorker.RunWorkerAsync(linkTransfer);
			}
		}

		private void ReceiveToolStripMenuItem_Click(object sender, EventArgs e) {
			if (backgroundWorker.IsBusy || !InterfaceIsOn()) return;
			// Kick off the background worker without a variable to transfer; this will receive a file
			backgroundWorker.RunWorkerAsync();
		}

		#endregion

		#region Editors

		IEditorForm ActiveEditor { get => ActiveMdiChild as IEditorForm; }

		private void ShowEditor(Form editor) {
			editor.MdiParent = this;
			editor.FormClosing += Editor_FormClosing;
			editor.Show();
		}

		private void NewProgramToolStripMenuItem_Click(object sender, EventArgs e) {
			ShowEditor(new ProgramEditor());
		}

		private void NewMatrixToolStripMenuItem_Click(object sender, EventArgs e) {
			ShowEditor(new MatrixEditor());
		}

		private void NewStatisticsDataToolStripMenuItem_Click(object sender, EventArgs e) {
			ShowEditor(new StatisticsDataEditor());
		}

		private void NewSolverEquationToolStripMenuItem_Click(object sender, EventArgs e) {
			ShowEditor(new SolverEquationEditor());
		}

		private void OpenFile(string fileName) {
			try {

				var linkTransfer = new LinkTransfer(fileName);

				IEditorForm editor = null;

				switch (linkTransfer.Head[0x00]) {
					case 0: // Matrix
						if (linkTransfer.Head[0x11] == 0x40) {
							// Matrix named '@' is statistics data
							editor = new StatisticsDataEditor();
						} else {
							editor = new MatrixEditor();
						}
						break;
					case 2: // Program
						editor = new ProgramEditor();
						break;
					case 3: // Solver equation
						editor = new SolverEquationEditor();
						break;
				}

				if (editor == null) {
					throw new NotSupportedException("Unsupported file type.");
				} else if (editor is Form editorForm) {
					try {
						editor.Open(linkTransfer);
						editor.FileName = fileName;
						editor.Dirty = false;
					} catch {
						editorForm.Dispose();
						throw;
					}
					ShowEditor(editorForm);
				} else {
					throw new NotSupportedException("File type editor can't be displayed.");
				}

			} catch (Exception ex) {
				MessageBox.Show(this, "Could not open '" + Path.GetFileName(fileName) + "': " + ex.Message, Application.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
			}
		}

		private void OpenFiles(string[] fileNames) {
			foreach (var fileName in fileNames) {
				OpenFile(fileName);
			}
		}

		private void OpenToolStripMenuItem_Click(object sender, EventArgs e) {
			openFileDialog.Filter = "EL-9300 Files (*.g1p;*.g1l;*.g1m;*.g1e)|*.g1p;*.g1l;*.g1m;*.g1e|EL-9300 Program (*.g1p)|*.g1p|EL-9300 Statistics Data (*.g1l)|*.g1l|EL-9300 Matrix (*.g1m)|*.g1m|EL-9300 Solver Equation (*.g1e)|*.g1e";
			if (openFileDialog.ShowDialog(this) == DialogResult.OK) {
				OpenFile(openFileDialog.FileName);
			}
		}

		private bool Save() {
			var editor = ActiveEditor;
			if (editor != null) {
				// Quick validation check
				if (editor is Form form && !form.ValidateChildren()) return false;
				// Proceed to try saving the editor
				var filename = editor.FileName;
				if (string.IsNullOrEmpty(filename)) {
					return SaveAs();
				} else {
					try {
						editor.Save().Save(filename);
						editor.Dirty = false;
						return true;
					} catch (Exception ex) {
						if (MessageBox.Show(this, "Could not save '" + Path.GetFileName(filename) + "': " + ex.Message, Application.ProductName, MessageBoxButtons.OKCancel, MessageBoxIcon.Exclamation, MessageBoxDefaultButton.Button1) == DialogResult.OK) {
							return SaveAs();
						}
					}
				}
			}
			return false;
		}

		private bool SaveAs() {
			var editor = ActiveEditor;
			if (editor != null) {
				// Quick validation check
				if (editor is Form form && !form.ValidateChildren()) return false;
				// Proceed to try saving the editor
				saveFileDialog.Filter = editor.FileDialogFilter;
				saveFileDialog.FileName = editor.FileDialogFileName;
				while (saveFileDialog.ShowDialog(this) == DialogResult.OK) {
					try {
						editor.Save().Save(saveFileDialog.FileName);
						editor.Dirty = false;
						editor.FileName = saveFileDialog.FileName;
						return true;
					} catch (Exception ex) {
						if (MessageBox.Show(this, "Could not save '" + Path.GetFileName(saveFileDialog.FileName) + "': " + ex.Message, Application.ProductName, MessageBoxButtons.RetryCancel, MessageBoxIcon.Exclamation, MessageBoxDefaultButton.Button1) == DialogResult.Cancel) break;
					}
				}
			}
			return false;
		}

		private void Editor_FormClosing(object sender, FormClosingEventArgs e) {
			if (sender is IEditorForm editor && editor.Dirty) {
				switch (MessageBox.Show(this, "Do you want to save changes" + (string.IsNullOrEmpty(editor.FileName) ? "" : (" to " + Path.GetFileName(editor.FileName))) + "?", Application.ProductName, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1)) {
					case DialogResult.Yes:
						e.Cancel = !Save();
						break;
					case DialogResult.No:
						e.Cancel = false;
						break;
					case DialogResult.Cancel:
						e.Cancel = true;
						break;
				}
			}
		}

		private void SaveToolStripMenuItem_Click(object sender, EventArgs e) {
			Save();
		}

		private void SaveAsToolStripMenuItem_Click(object sender, EventArgs e) {
			SaveAs();
		}

		#endregion

		#region MDI

		private readonly List<ToolStripItem> mdiWindowToolStripItems = new List<ToolStripItem>();

		private void WindowToolStripMenuItem_DropDownOpening(object sender, EventArgs e) {

			foreach (var item in mdiWindowToolStripItems) {
				windowToolStripMenuItem.DropDownItems.Remove(item);
				item.Dispose();
			}
			mdiWindowToolStripItems.Clear();

			if (MdiChildren.Length > 0) {
				
				var separator = new ToolStripSeparator();
				mdiWindowToolStripItems.Add(separator);
				windowToolStripMenuItem.DropDownItems.Add(separator);

				foreach (var child in MdiChildren) {
					var item = new ToolStripMenuItem((mdiWindowToolStripItems.Count < 10 ? ("&" + mdiWindowToolStripItems.Count.ToString(CultureInfo.InvariantCulture) + " ") : "") + child.Text) {
						Tag = child,
						Checked = child == ActiveMdiChild
					};
					item.Click += MdiWindowItem_Click;
					mdiWindowToolStripItems.Add(item);
					windowToolStripMenuItem.DropDownItems.Add(item);
				}
				
			}
		}

		private void MdiWindowItem_Click(object sender, EventArgs e) {
			if (sender is ToolStripMenuItem toolStripMenuItem && toolStripMenuItem.Tag is Form form) {
				ActivateMdiChild(form);
				form.Focus();
			}
		}

		private void ArrangeIconsToolStripMenuItem_Click(object sender, EventArgs e) {
			LayoutMdi(MdiLayout.ArrangeIcons);
		}

		private void CascadeToolStripMenuItem_Click(object sender, EventArgs e) {
			LayoutMdi(MdiLayout.Cascade);
		}

		private void HorizontalToolStripMenuItem_Click(object sender, EventArgs e) {
			LayoutMdi(MdiLayout.TileHorizontal);
		}

		private void VerticalToolStripMenuItem_Click(object sender, EventArgs e) {
			LayoutMdi(MdiLayout.TileVertical);
		}

		private void CloseAllToolStripMenuItem_Click(object sender, EventArgs e) {
			foreach (var item in MdiChildren) {
				item.Close();
			}
		}

		private void Main_MdiChildActivate(object sender, EventArgs e) {
			if (ActiveEditor is ITokenInsertable) {
				ResetFunctionMenuVisibility(functionsToolStripMenuItem);
				functionsToolStripMenuItem.Enabled = true;
			} else {
				functionsToolStripMenuItem.Enabled = false;
			}
		}

		#endregion

		#region Grouping/Ungrouping

		private void UngroupFilesToolStripMenuItem_Click(object sender, EventArgs e) {
			openFileDialog.Filter = GetFileDialogFilter(true, null);
			if (openFileDialog.ShowDialog() == DialogResult.OK) {
				var groupFile = new LinkTransfer(openFileDialog.FileName);
				foreach (var item in groupFile.GetSubItems()) {
					saveFileDialog.Filter = GetFileDialogFilter(false, item.GetFileName());
					saveFileDialog.FileName = item.GetFileName();
					if (saveFileDialog.ShowDialog(this) == DialogResult.OK) {
						item.Save(saveFileDialog.FileName);
					}
				}
			}
		}

		#endregion

	}
}
