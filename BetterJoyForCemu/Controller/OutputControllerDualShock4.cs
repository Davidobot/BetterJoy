using System;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.DualShock4;

namespace BetterJoyForCemu.Controller {
	public enum DpadDirection {
		None,
		Northwest,
		West,
		Southwest,
		South,
		Southeast,
		East,
		Northeast,
		North,
	}

	public struct OutputControllerDualShock4InputState {
		public bool triangle;
		public bool circle;
		public bool cross;
		public bool square;

		public bool trigger_left;
		public bool trigger_right;

		public bool shoulder_left;
		public bool shoulder_right;

		public bool options;
		public bool share;
		public bool ps;
		public bool touchpad;

		public bool thumb_left;
		public bool thumb_right;

		public DpadDirection dPad;

		public byte thumb_left_x;
		public byte thumb_left_y;
		public byte thumb_right_x;
		public byte thumb_right_y;

		public byte trigger_left_value;
		public byte trigger_right_value;

		// IMU state, filled by MapToDualShock4Input when the Ds4Motion setting is enabled.
		// DS4 gyro order: pitch / yaw / roll, in DS4 counts (~16.384 counts per deg/s).
		public short gyro_x;
		public short gyro_y;
		public short gyro_z;

		// DS4 accelerometer order: lateral / vertical / longitudinal, in DS4 counts (~8192 counts per 1G).
		public short accel_x;
		public short accel_y;
		public short accel_z;

		public bool IsEqual(OutputControllerDualShock4InputState other) {
			bool buttons = triangle == other.triangle
				&& circle == other.circle
				&& cross == other.cross
				&& square == other.square
				&& trigger_left == other.trigger_left
				&& trigger_right == other.trigger_right
				&& shoulder_left == other.shoulder_left
				&& shoulder_right == other.shoulder_right
				&& options == other.options
				&& share == other.share
				&& ps == other.ps
				&& touchpad == other.touchpad
				&& thumb_left == other.thumb_left
				&& thumb_right == other.thumb_right
				&& dPad == other.dPad;

			bool axis = thumb_left_x == other.thumb_left_x
				&& thumb_left_y == other.thumb_left_y
				&& thumb_right_x == other.thumb_right_x
				&& thumb_right_y == other.thumb_right_y;

			bool triggers = trigger_left_value == other.trigger_left_value
				&& trigger_right_value == other.trigger_right_value;

			bool imu = gyro_x == other.gyro_x
				&& gyro_y == other.gyro_y
				&& gyro_z == other.gyro_z
				&& accel_x == other.accel_x
				&& accel_y == other.accel_y
				&& accel_z == other.accel_z;

			return buttons && axis && triggers && imu;
		}
	}

	public class OutputControllerDualShock4 {
		private IDualShock4Controller controller;

		private OutputControllerDualShock4InputState current_state;

		// Raw HID input report (the 63 bytes following Report ID 0x01) submitted to
		// ViGEmBus. It is built by hand so the motion sensor fields (offsets 12..23)
		// can be filled; the typed SetButtonState/SetAxisValue API never touches them.
		private readonly byte[] rawReport = new byte[63];
		private byte reportSeq = 0;
		private ushort sensorTimestamp = 0;

		public delegate void DualShock4FeedbackReceivedEventHandler(DualShock4FeedbackReceivedEventArgs e);
		public event DualShock4FeedbackReceivedEventHandler FeedbackReceived;

		public OutputControllerDualShock4() {
			controller = Program.emClient.CreateDualShock4Controller();
			Init();
		}

		public OutputControllerDualShock4(ushort vendor_id, ushort product_id) {
			controller = Program.emClient.CreateDualShock4Controller(vendor_id, product_id);
			Init();
		}

		private void Init() {
			controller.AutoSubmitReport = false;
			controller.FeedbackReceived += FeedbackReceivedRcv;
		}

		private void FeedbackReceivedRcv(object _sender, DualShock4FeedbackReceivedEventArgs e) {
			FeedbackReceived(e);
		}

		public void Connect() {
			controller.Connect();
		}

		public void Disconnect() {
			controller.Disconnect();
		}

		public bool UpdateInput(OutputControllerDualShock4InputState new_state) {
			if (current_state.IsEqual(new_state)) {
				return false;
			}

			DoUpdateInput(new_state);

			return true;
		}

		private void DoUpdateInput(OutputControllerDualShock4InputState new_state) {
			byte[] r = rawReport;

			// Sticks (0..255, 128 = centred)
			r[0] = new_state.thumb_left_x;
			r[1] = new_state.thumb_left_y;
			r[2] = new_state.thumb_right_x;
			r[3] = new_state.thumb_right_y;

			// Buttons: low nibble = D-Pad hat, then face buttons, shoulders, digital
			// triggers, then system buttons in the high byte.
			ushort buttons = DpadToHat(new_state.dPad);
			if (new_state.square) buttons |= 0x0010;
			if (new_state.cross) buttons |= 0x0020;
			if (new_state.circle) buttons |= 0x0040;
			if (new_state.triangle) buttons |= 0x0080;
			if (new_state.shoulder_left) buttons |= 0x0100;
			if (new_state.shoulder_right) buttons |= 0x0200;
			if (new_state.trigger_left) buttons |= 0x0400;
			if (new_state.trigger_right) buttons |= 0x0800;
			if (new_state.share) buttons |= 0x1000;
			if (new_state.options) buttons |= 0x2000;
			if (new_state.thumb_left) buttons |= 0x4000;
			if (new_state.thumb_right) buttons |= 0x8000;
			r[4] = (byte)(buttons & 0xFF);
			r[5] = (byte)((buttons >> 8) & 0xFF);

			// Special buttons (PS / touchpad click) plus the 6-bit report sequence counter.
			reportSeq = (byte)((reportSeq + 1) & 0x3F);
			r[6] = (byte)((reportSeq << 2)
				| (new_state.ps ? 0x01 : 0)
				| (new_state.touchpad ? 0x02 : 0));

			// Analog triggers
			r[7] = new_state.trigger_left_value;
			r[8] = new_state.trigger_right_value;

			// Motion sensor timestamp (wrapping 16-bit counter, ~160 ticks per report)
			sensorTimestamp = (ushort)(sensorTimestamp + 160);
			r[9] = (byte)(sensorTimestamp & 0xFF);
			r[10] = (byte)((sensorTimestamp >> 8) & 0xFF);

			// Gyroscope (pitch / yaw / roll) then accelerometer (lateral / vertical /
			// longitudinal), 16-bit little-endian, exactly like a wired DualShock 4.
			WriteInt16(r, 12, new_state.gyro_x);
			WriteInt16(r, 14, new_state.gyro_y);
			WriteInt16(r, 16, new_state.gyro_z);
			WriteInt16(r, 18, new_state.accel_x);
			WriteInt16(r, 20, new_state.accel_y);
			WriteInt16(r, 22, new_state.accel_z);

			// Power status: 0x0B = fully charged, wired connection.
			r[29] = 0x0B;

			// Touchpad: one packet with all fingers marked inactive (0x80) so Steam
			// Input doesn't register ghost touches.
			r[32] = 0x01;
			r[34] = 0x80;
			r[38] = 0x80;
			r[43] = 0x80;
			r[47] = 0x80;
			r[52] = 0x80;
			r[56] = 0x80;

			controller.SubmitRawReport(r);

			current_state = new_state;
		}

		private static void WriteInt16(byte[] buffer, int offset, short value) {
			buffer[offset] = (byte)(value & 0xFF);
			buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
		}

		private static ushort DpadToHat(DpadDirection dPad) {
			switch (dPad) {
				case DpadDirection.North: return 0;
				case DpadDirection.Northeast: return 1;
				case DpadDirection.East: return 2;
				case DpadDirection.Southeast: return 3;
				case DpadDirection.South: return 4;
				case DpadDirection.Southwest: return 5;
				case DpadDirection.West: return 6;
				case DpadDirection.Northwest: return 7;
				default: return 8; // None / released
			}
		}
	}
}
