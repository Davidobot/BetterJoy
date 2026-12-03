using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace BetterJoyForCemu.Controller {
	// Drives the HidHide driver through its command line client (HidHideCLI.exe).
	//
	// Why not the Nefarius.Drivers.HidHide NuGet client: current versions only ship
	// netstandard2.0 / net6+ assemblies, which are painful to consume from this
	// net461 (packages.config) project. The CLI supports sequenced commands and
	// needs no elevation on this setup.
	//
	// HidHide matches FULL device instance paths, and Bluetooth reconnections hand
	// out new instance ids, so the hide list is re-applied every time a controller
	// attaches and dropped again on shutdown.
	static class HidHideSupport {
		const string CliPath = @"C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe";
		static readonly List<string> hiddenEntries = new List<string>();
		static bool warnedUnavailable = false;

		public static bool Available {
			get { return File.Exists(CliPath); }
		}

		// Derives the HidHide device entry ("HID\{device}\{instance}") from a hidapi
		// device path ("\\?\HID#{device}#{instance}#{interface}").
		public static string EntryFromHidapiPath(string path) {
			string[] parts = path.Split('#');
			if (parts.Length < 3) return null;
			return "HID\\" + parts[1] + "\\" + parts[2];
		}

		// Activates cloaking, makes sure this process may still see the physical pad,
		// and hides the freshly attached controller instance. Order matters: the
		// allow-list entry must exist BEFORE the device gets hidden, and each step
		// waits for completion so the sequence is deterministic.
		public static void HideController(string hidapiPath) {
			if (!Available) {
				if (!warnedUnavailable) {
					warnedUnavailable = true;
					Program.form.console.AppendText("HidHide not found - the physical controller will stay visible while BetterJoy runs.\r\n");
				}
				return;
			}

			string entry = EntryFromHidapiPath(hidapiPath);
			if (entry == null) return;

			Run("--app-reg \"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\"");
			Run("--cloak-on");
			Run("--dev-hide \"" + entry + "\"");
			hiddenEntries.Add(entry);
			Program.form.console.AppendText("HidHide: physical controller hidden (" + entry + ")\r\n");
		}

		// Makes the physical controller visible again (normal-play mode).
		public static void ReleaseAll() {
			if (!Available) return;
			foreach (string entry in hiddenEntries) {
				Run("--dev-unhide \"" + entry + "\"");
			}
			hiddenEntries.Clear();
			Run("--cloak-off");
		}

		static void Run(string arguments) {
			try {
				ProcessStartInfo psi = new ProcessStartInfo();
				psi.FileName = CliPath;
				psi.Arguments = arguments;
				psi.UseShellExecute = false;
				psi.CreateNoWindow = true;
				using (Process p = Process.Start(psi)) {
					p.WaitForExit(2000);
				}
			} catch (Exception e) {
				Program.form.console.AppendText("HidHide: failed to run CLI - " + e.Message + "\r\n");
			}
		}
	}
}
