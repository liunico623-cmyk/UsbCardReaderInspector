using System;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace UsbCardReaderInspector
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                NativeMethods.SetProcessDPIAware();
            }
            catch
            {
                // Ignore if DPI awareness is already set
            }

            // Optional CLI self-test flag (--dump [outputFile]) to verify enumeration cleanly in UTF-8 without opening GUI
            if (args != null && args.Length > 0 && string.Equals(args[0], "--dump", StringComparison.OrdinalIgnoreCase))
            {
                UsbEnumerator enumerator = new UsbEnumerator();
                UsbTreeNode root = enumerator.EnumerateAll();
                StringBuilder sb = new StringBuilder();
                AppendTreeDump(root, 0, sb);
                if (args.Length > 1 && !string.IsNullOrEmpty(args[1]))
                {
                    System.IO.File.WriteAllText(args[1], sb.ToString(), new UTF8Encoding(true));
                }
                else
                {
                    try { Console.OutputEncoding = Encoding.UTF8; } catch { }
                    Console.Write(sb.ToString());
                }
                return 0;
            }

            Application app = new Application();
            app.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e)
            {
                e.Handled = true;
                MessageBox.Show(
                    "检测到未处理异常（已安全拦截，不会闪退）:\n\n" + e.Exception.Message,
                    "USB 读卡器主控分析工具",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            };

            MainWindow window = new MainWindow();
            return app.Run(window);
        }

        private static void AppendTreeDump(UsbTreeNode node, int indent, StringBuilder sb)
        {
            if (node == null) return;
            if (node.Kind == UsbNodeKind.EmptyPort) return;

            string pad = new string(' ', indent * 2);
            sb.AppendLine(pad + "- " + node.DisplayName +
                (node.ChipGuess != null && node.Kind == UsbNodeKind.Device
                    ? "  ==> [" + node.ChipGuess.CategoryBadge + "] " + node.ChipGuess.BrandName + " | " + node.ChipGuess.SuspectedModel
                    : ""));

            if (!string.IsNullOrEmpty(node.AccessWarning))
            {
                sb.AppendLine(pad + "    [WARN] " + node.AccessWarning);
            }

            if (node.Descriptor != null && node.Descriptor.HasDescriptor)
            {
                sb.AppendLine(pad + string.Format("    [DESC] VID={0} PID={1} bcdDev={2} bcdUSB={3} Speed={4} Mfg='{5}' Prod='{6}' SN='{7}'",
                    node.Descriptor.VidHex,
                    node.Descriptor.PidHex,
                    node.Descriptor.BcdDeviceFormatted,
                    node.Descriptor.BcdUsbFormatted,
                    node.Descriptor.ConnectionSpeedText,
                    node.Descriptor.ManufacturerString,
                    node.Descriptor.ProductString,
                    node.Descriptor.SerialNumberString));
            }

            if (node.ScsiDevices != null)
            {
                foreach (ScsiInquiryInfo scsi in node.ScsiDevices)
                {
                    StorageHealthAndCapacityInfo hc = scsi.HealthAndCapacity;
                    sb.AppendLine(pad + "    [SCSI] VEN='" + scsi.VendorId +
                        "' | PROD='" + scsi.ProductId +
                        "' | REV='" + scsi.ProductRevision +
                        "' | Disk=" + scsi.PhysicalDriveNumber +
                        " | Drive=" + scsi.DriveLetters +
                        " | Method=" + scsi.QueryMethod +
                        (string.IsNullOrEmpty(scsi.ErrorMessage) ? "" : (" | Err=" + scsi.ErrorMessage)));
                    if (hc != null)
                    {
                        sb.AppendLine(pad + string.Format("      [CAP/HLT/NAND] Present={0} | Total={1} | Free={2} | Health={3} | Flash={4}",
                            hc.MediaPresent,
                            hc.PartitionTotalBytes > 0 ? ChipDatabase.FormatBytes(hc.PartitionTotalBytes) : (hc.PhysicalBytes > 0 ? ChipDatabase.FormatBytes(hc.PhysicalBytes) : "-"),
                            hc.PartitionTotalBytes > 0 ? ChipDatabase.FormatBytes(hc.FreeBytes) : "-",
                            hc.HealthSummary,
                            hc.FlashSummary));
                    }
                }
            }

            foreach (UsbTreeNode child in node.Children)
            {
                AppendTreeDump(child, indent + 1, sb);
            }
        }
    }
}
