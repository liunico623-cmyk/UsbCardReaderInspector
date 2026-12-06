using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace UsbCardReaderInspector
{
    public class UsbEnumerator
    {
        private class PnpNodeInfo
        {
            public uint DevInst;
            public string InstanceId;
            public string DriverKey;
            public string FriendlyName;
            public string DeviceDesc;
            public string Service;
            public string LocationInfo;
            public string HardwareIds;
        }

        private class DiskInterfaceInfo
        {
            public uint DevInst;
            public string DevicePath;
            public string InstanceId;
            public string HardwareIds;
        }

        private Dictionary<uint, PnpNodeInfo> _pnpByDevInst;
        private Dictionary<string, PnpNodeInfo> _pnpByDriverKey;
        private List<DiskInterfaceInfo> _diskInterfaces;
        private Dictionary<int, List<string>> _driveLettersByDiskNum;

        public UsbTreeNode EnumerateAll()
        {
            BuildPnpAndDiskCache();

            UsbTreeNode root = new UsbTreeNode();
            root.UniqueKey = "COMPUTER_ROOT";
            root.Kind = UsbNodeKind.Computer;
            root.DisplayName = Environment.MachineName + " (本地计算机 USB 拓扑)";
            root.SubLabel = "Windows SetupAPI + USB Hub IOCTL + SCSI INQUIRY";

            Guid hcGuid = NativeMethods.GUID_DEVINTERFACE_USB_HOST_CONTROLLER;
            IntPtr devInfoSet = NativeMethods.SetupDiGetClassDevs(
                ref hcGuid,
                null,
                IntPtr.Zero,
                NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);

            if (devInfoSet == NativeMethods.INVALID_HANDLE_VALUE || devInfoSet == IntPtr.Zero)
            {
                root.AccessWarning = "无法调用 SetupDiGetClassDevs 枚举 USB 主机控制器 (Win32 Error: " + Marshal.GetLastWin32Error() + ")";
                return root;
            }

            try
            {
                uint index = 0;
                while (true)
                {
                    NativeMethods.SP_DEVICE_INTERFACE_DATA ifData = new NativeMethods.SP_DEVICE_INTERFACE_DATA();
                    ifData.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.SP_DEVICE_INTERFACE_DATA));

                    if (!NativeMethods.SetupDiEnumDeviceInterfaces(devInfoSet, IntPtr.Zero, ref hcGuid, index, ref ifData))
                    {
                        break;
                    }
                    index++;

                    NativeMethods.SP_DEVINFO_DATA devInfoData = new NativeMethods.SP_DEVINFO_DATA();
                    devInfoData.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.SP_DEVINFO_DATA));

                    string hcPath = GetDeviceInterfaceDetailPath(devInfoSet, ref ifData, ref devInfoData);
                    if (string.IsNullOrEmpty(hcPath)) continue;

                    string desc = GetDeviceRegistryString(devInfoSet, ref devInfoData, NativeMethods.SPDRP_DEVICEDESC);
                    string friendly = GetDeviceRegistryString(devInfoSet, ref devInfoData, NativeMethods.SPDRP_FRIENDLYNAME);
                    string instanceId = GetDeviceInstanceId(devInfoSet, ref devInfoData);
                    string service = GetDeviceRegistryString(devInfoSet, ref devInfoData, NativeMethods.SPDRP_SERVICE);

                    UsbTreeNode hcNode = new UsbTreeNode();
                    hcNode.Parent = root;
                    hcNode.Kind = UsbNodeKind.HostController;
                    hcNode.UniqueKey = "HC|" + (string.IsNullOrEmpty(instanceId) ? hcPath : instanceId);
                    hcNode.PnpInstanceId = instanceId;
                    hcNode.PnpDeviceDesc = desc;
                    hcNode.PnpFriendlyName = friendly;
                    hcNode.PnpService = service;
                    hcNode.DisplayName = !string.IsNullOrEmpty(friendly) ? friendly : (!string.IsNullOrEmpty(desc) ? desc : "USB Host Controller");
                    hcNode.HubName = hcPath;
                    hcNode.ChipGuess = ChipDatabase.AnalyzeDevice(hcNode);

                    IntPtr hHc = OpenDeviceHandleForIoctl(hcPath);
                    if (hHc != NativeMethods.INVALID_HANDLE_VALUE)
                    {
                        try
                        {
                            string rootHubName = GetRootHubName(hHc);
                            if (!string.IsNullOrEmpty(rootHubName))
                            {
                                UsbTreeNode rootHubNode = new UsbTreeNode();
                                rootHubNode.Parent = hcNode;
                                rootHubNode.Kind = UsbNodeKind.RootHub;
                                rootHubNode.UniqueKey = hcNode.UniqueKey + "|ROOTHUB";
                                rootHubNode.HubName = rootHubName;
                                rootHubNode.DisplayName = "USB 根集线器 (Root Hub)";

                                EnumerateHub(rootHubName, rootHubNode, 0);
                                rootHubNode.ChipGuess = ChipDatabase.AnalyzeDevice(rootHubNode);
                                hcNode.Children.Add(rootHubNode);
                            }
                            else
                            {
                                hcNode.AccessWarning = "无法读取 Root Hub 名称 (Error: " + Marshal.GetLastWin32Error() + ")";
                            }
                        }
                        finally
                        {
                            NativeMethods.CloseHandle(hHc);
                        }
                    }
                    else
                    {
                        hcNode.AccessWarning = "打开主机控制器句柄受限 (Error: " + Marshal.GetLastWin32Error() + ")，可能需更高权限";
                    }

                    root.Children.Add(hcNode);
                }
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(devInfoSet);
            }

            return root;
        }

        private void EnumerateHub(string hubSymbolicName, UsbTreeNode hubNode, int depth)
        {
            if (depth > 8) return; // safety guard against cycles

            string fullHubPath = hubSymbolicName.StartsWith(@"\\.\") || hubSymbolicName.StartsWith(@"\\?\")
                ? hubSymbolicName
                : @"\\.\" + hubSymbolicName;

            IntPtr hHub = OpenDeviceHandleForIoctl(fullHubPath);
            if (hHub == NativeMethods.INVALID_HANDLE_VALUE)
            {
                hubNode.AccessWarning = "无法打开集线器句柄 (Error: " + Marshal.GetLastWin32Error() + ")";
                return;
            }

            try
            {
                int nodeInfoSize = Marshal.SizeOf(typeof(NativeMethods.USB_NODE_INFORMATION));
                IntPtr nodeInfoPtr = Marshal.AllocHGlobal(nodeInfoSize);
                int numPorts = 0;
                try
                {
                    ZeroMemory(nodeInfoPtr, nodeInfoSize);
                    uint bytesReturned;
                    bool ok = NativeMethods.DeviceIoControl(
                        hHub,
                        NativeMethods.IOCTL_USB_GET_NODE_INFORMATION,
                        nodeInfoPtr,
                        (uint)nodeInfoSize,
                        nodeInfoPtr,
                        (uint)nodeInfoSize,
                        out bytesReturned,
                        IntPtr.Zero);

                    if (ok)
                    {
                        NativeMethods.USB_NODE_INFORMATION info = (NativeMethods.USB_NODE_INFORMATION)Marshal.PtrToStructure(
                            nodeInfoPtr, typeof(NativeMethods.USB_NODE_INFORMATION));
                        numPorts = info.HubInformation.HubDescriptor.bNumberOfPorts;
                        hubNode.NumberOfPorts = numPorts;
                        if (hubNode.Kind == UsbNodeKind.RootHub)
                        {
                            hubNode.DisplayName = string.Format("USB 根集线器 ({0} 个端口)", numPorts);
                        }
                        else
                        {
                            hubNode.SubLabel = string.Format("{0} 端口集线器", numPorts);
                        }
                    }
                    else
                    {
                        hubNode.AccessWarning = "查询 Hub 信息失败 (Error: " + Marshal.GetLastWin32Error() + ")";
                        return;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(nodeInfoPtr);
                }

                for (uint port = 1; port <= (uint)numPorts; port++)
                {
                    EnumerateHubPort(hHub, hubNode, port, depth);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(hHub);
            }
        }

        private void EnumerateHubPort(IntPtr hHub, UsbTreeNode parentHubNode, uint portIndex, int depth)
        {
            const int bufSize = 1024;
            IntPtr connPtr = Marshal.AllocHGlobal(bufSize);
            try
            {
                ZeroMemory(connPtr, bufSize);
                Marshal.WriteInt32(connPtr, 0, (int)portIndex);

                uint bytesReturned;
                bool ok = NativeMethods.DeviceIoControl(
                    hHub,
                    NativeMethods.IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX,
                    connPtr,
                    (uint)bufSize,
                    connPtr,
                    (uint)bufSize,
                    out bytesReturned,
                    IntPtr.Zero);

                if (!ok)
                {
                    UsbTreeNode errPort = new UsbTreeNode();
                    errPort.Parent = parentHubNode;
                    errPort.Kind = UsbNodeKind.EmptyPort;
                    errPort.PortNumber = (int)portIndex;
                    errPort.UniqueKey = parentHubNode.UniqueKey + "|P" + portIndex;
                    errPort.DisplayName = string.Format("[Port {0}] 查询失败 (Err {1})", portIndex, Marshal.GetLastWin32Error());
                    errPort.ChipGuess = ChipDatabase.AnalyzeDevice(errPort);
                    parentHubNode.Children.Add(errPort);
                    return;
                }

                NativeMethods.USB_NODE_CONNECTION_INFORMATION_EX connInfo =
                    (NativeMethods.USB_NODE_CONNECTION_INFORMATION_EX)Marshal.PtrToStructure(
                        connPtr, typeof(NativeMethods.USB_NODE_CONNECTION_INFORMATION_EX));

                if (connInfo.ConnectionStatus == 0) // NoDeviceConnected
                {
                    UsbTreeNode emptyNode = new UsbTreeNode();
                    emptyNode.Parent = parentHubNode;
                    emptyNode.Kind = UsbNodeKind.EmptyPort;
                    emptyNode.PortNumber = (int)portIndex;
                    emptyNode.UniqueKey = parentHubNode.UniqueKey + "|P" + portIndex;
                    emptyNode.DisplayName = string.Format("[Port {0}] 空闲端口", portIndex);
                    emptyNode.Descriptor.ConnectionStatusText = "NoDeviceConnected";
                    emptyNode.ChipGuess = ChipDatabase.AnalyzeDevice(emptyNode);
                    parentHubNode.Children.Add(emptyNode);
                    return;
                }

                UsbTreeNode devNode = new UsbTreeNode();
                devNode.Parent = parentHubNode;
                devNode.PortNumber = (int)portIndex;
                devNode.Kind = connInfo.DeviceIsHub != 0 ? UsbNodeKind.ExternalHub : UsbNodeKind.Device;

                // Fill device descriptor
                UsbDeviceDescriptorInfo d = devNode.Descriptor;
                d.HasDescriptor = connInfo.DeviceDescriptor.bLength >= 18;
                d.BcdUsb = connInfo.DeviceDescriptor.bcdUSB;
                d.DeviceClass = connInfo.DeviceDescriptor.bDeviceClass;
                d.DeviceSubClass = connInfo.DeviceDescriptor.bDeviceSubClass;
                d.DeviceProtocol = connInfo.DeviceDescriptor.bDeviceProtocol;
                d.MaxPacketSize0 = connInfo.DeviceDescriptor.bMaxPacketSize0;
                d.VendorId = connInfo.DeviceDescriptor.idVendor;
                d.ProductId = connInfo.DeviceDescriptor.idProduct;
                d.BcdDevice = connInfo.DeviceDescriptor.bcdDevice;
                d.ManufacturerIndex = connInfo.DeviceDescriptor.iManufacturer;
                d.ProductIndex = connInfo.DeviceDescriptor.iProduct;
                d.SerialNumberIndex = connInfo.DeviceDescriptor.iSerialNumber;
                d.NumConfigurations = connInfo.DeviceDescriptor.bNumConfigurations;
                d.CurrentConfigurationValue = connInfo.CurrentConfigurationValue;
                d.DeviceAddress = connInfo.DeviceAddress;
                d.NumberOfOpenPipes = connInfo.NumberOfOpenPipes;
                d.ConnectionStatusText = FormatConnectionStatus(connInfo.ConnectionStatus);
                d.ConnectionSpeedText = QueryExtendedSpeed(hHub, portIndex, connInfo.Speed);

                // Read USB String Descriptors directly from Hub
                ushort langId = QueryFirstLanguageId(hHub, portIndex);
                d.LanguageId = langId;
                if (d.ManufacturerIndex > 0)
                {
                    d.ManufacturerString = QueryStringDescriptor(hHub, portIndex, d.ManufacturerIndex, langId);
                }
                if (d.ProductIndex > 0)
                {
                    d.ProductString = QueryStringDescriptor(hHub, portIndex, d.ProductIndex, langId);
                }
                if (d.SerialNumberIndex > 0)
                {
                    d.SerialNumberString = QueryStringDescriptor(hHub, portIndex, d.SerialNumberIndex, langId);
                }

                // Read Configuration Descriptor (interfaces, endpoints, MaxPower)
                QueryConfigurationDescriptor(hHub, portIndex, d);

                // Match DriverKeyName -> Windows PnP DevInst
                string driverKey = GetDriverKeyName(hHub, portIndex);
                devNode.DriverKeyName = driverKey ?? string.Empty;

                PnpNodeInfo pnpInfo = null;
                if (!string.IsNullOrEmpty(driverKey) && _pnpByDriverKey.TryGetValue(driverKey, out pnpInfo))
                {
                    devNode.PnpInstanceId = pnpInfo.InstanceId ?? string.Empty;
                    devNode.PnpFriendlyName = pnpInfo.FriendlyName ?? string.Empty;
                    devNode.PnpDeviceDesc = pnpInfo.DeviceDesc ?? string.Empty;
                    devNode.PnpService = pnpInfo.Service ?? string.Empty;
                    devNode.PnpLocation = pnpInfo.LocationInfo ?? string.Empty;
                }

                // Stable unique key for hot-plug diffing
                string keyTail = !string.IsNullOrEmpty(devNode.PnpInstanceId)
                    ? devNode.PnpInstanceId
                    : string.Format("{0}:{1}:{2}", d.VidHex, d.PidHex, d.SerialNumberString);
                devNode.UniqueKey = parentHubNode.UniqueKey + "|P" + portIndex + "|" + keyTail;

                // Determine if Mass Storage / Card Reader
                bool hasMassStorageInterface = false;
                foreach (UsbInterfaceInfo iface in d.Interfaces)
                {
                    if (iface.IsMassStorage)
                    {
                        hasMassStorageInterface = true;
                        break;
                    }
                }
                bool isUsbstorService = !string.IsNullOrEmpty(devNode.PnpService) &&
                    (devNode.PnpService.Equals("USBSTOR", StringComparison.OrdinalIgnoreCase) ||
                     devNode.PnpService.Equals("UASPStor", StringComparison.OrdinalIgnoreCase));

                // Find all descendant Disk / Card Reader LUNs for non-hub USB devices (even with NO SD/TF card inserted!)
                if (connInfo.DeviceIsHub == 0 && pnpInfo != null)
                {
                    CollectScsiInquiryForUsbDevInst(pnpInfo.DevInst, devNode);
                }

                devNode.IsMassStorageOrReader = (connInfo.DeviceIsHub == 0) &&
                    (hasMassStorageInterface || isUsbstorService || devNode.ScsiDevices.Count > 0);

                // Run Chip Recognizer
                devNode.ChipGuess = ChipDatabase.AnalyzeDevice(devNode);

                // Build clean DisplayName for tree
                string label = !string.IsNullOrEmpty(d.ProductString)
                    ? d.ProductString
                    : (!string.IsNullOrEmpty(devNode.PnpFriendlyName)
                        ? devNode.PnpFriendlyName
                        : (!string.IsNullOrEmpty(devNode.PnpDeviceDesc) ? devNode.PnpDeviceDesc : "USB Device"));

                string vidPidTag = d.HasDescriptor ? string.Format(" [{0}:{1}]", d.VidHex, d.PidHex) : "";
                devNode.DisplayName = string.Format("[Port {0}] {1}{2}", portIndex, label, vidPidTag);

                if (devNode.IsMassStorageOrReader && devNode.ChipGuess.IsKnownControllerVendor)
                {
                    devNode.SubLabel = devNode.ChipGuess.BrandName;
                }

                // If External Hub, recurse into its downstream ports
                if (connInfo.DeviceIsHub != 0)
                {
                    string extHubName = GetExternalHubName(hHub, portIndex);
                    if (!string.IsNullOrEmpty(extHubName))
                    {
                        devNode.HubName = extHubName;
                        EnumerateHub(extHubName, devNode, depth + 1);
                    }
                }

                parentHubNode.Children.Add(devNode);
            }
            finally
            {
                Marshal.FreeHGlobal(connPtr);
            }
        }

        private void CollectScsiInquiryForUsbDevInst(uint usbDevInst, UsbTreeNode targetNode)
        {
            // Collect all descendant DevInsts of this USB device
            HashSet<uint> descendants = new HashSet<uint>();
            CollectDescendants(usbDevInst, descendants);

            HashSet<uint> handledDiskInsts = new HashSet<uint>();

            // 1. Match active GUID_DEVINTERFACE_DISK interfaces belonging to this USB device
            foreach (DiskInterfaceInfo disk in _diskInterfaces)
            {
                if (descendants.Contains(disk.DevInst))
                {
                    handledDiskInsts.Add(disk.DevInst);
                    ScsiInquiryInfo scsi = QueryDiskScsiInquiry(disk.DevicePath, disk.InstanceId, disk.HardwareIds, targetNode);
                    targetNode.ScsiDevices.Add(scsi);
                }
            }

            // 2. Fallback: check descendant PnP nodes with USBSTOR\ or SCSI\ even if Disk interface wasn't exposed
            foreach (uint childInst in descendants)
            {
                if (childInst == usbDevInst || handledDiskInsts.Contains(childInst)) continue;

                PnpNodeInfo childPnp;
                if (_pnpByDevInst.TryGetValue(childInst, out childPnp))
                {
                    string id = childPnp.InstanceId ?? string.Empty;
                    if (id.StartsWith("USBSTOR\\", StringComparison.OrdinalIgnoreCase) ||
                        id.StartsWith("SCSI\\", StringComparison.OrdinalIgnoreCase))
                    {
                        ScsiInquiryInfo scsi = new ScsiInquiryInfo();
                        scsi.PnpInstanceId = id;
                        scsi.HardwareId = childPnp.HardwareIds ?? string.Empty;
                        ParseUsbstorIdentifiers(id, childPnp.HardwareIds, scsi);
                        scsi.VendorId = scsi.UsbstorVen;
                        scsi.ProductId = scsi.UsbstorProd;
                        scsi.ProductRevision = scsi.UsbstorRev;
                        scsi.QueryMethod = "Windows PnP USBSTOR/SCSI 节点解析";
                        scsi.QuerySucceeded = !string.IsNullOrEmpty(scsi.VendorId) || !string.IsNullOrEmpty(scsi.ProductId);
                        ChipDatabase.AnalyzeFlashInfo(scsi, targetNode);
                        targetNode.ScsiDevices.Add(scsi);
                    }
                }
            }
        }

        private ScsiInquiryInfo QueryDiskScsiInquiry(string diskPath, string instanceId, string hardwareIds, UsbTreeNode parentNode)
        {
            ScsiInquiryInfo info = new ScsiInquiryInfo();
            info.DiskDevicePath = diskPath ?? string.Empty;
            info.PnpInstanceId = instanceId ?? string.Empty;
            info.HardwareId = hardwareIds ?? string.Empty;
            ParseUsbstorIdentifiers(instanceId, hardwareIds, info);

            // Open with desiredAccess = 0 (metadata query only) -> NO ADMIN REQUIRED!
            IntPtr hDisk = NativeMethods.CreateFile(
                diskPath,
                0,
                NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
                IntPtr.Zero,
                NativeMethods.OPEN_EXISTING,
                0,
                IntPtr.Zero);

            if (hDisk == NativeMethods.INVALID_HANDLE_VALUE)
            {
                int err = Marshal.GetLastWin32Error();
                info.ErrorMessage = string.Format("打开磁盘设备路径失败 (Error {0})，已回退至 PnP 标识", err);
                info.VendorId = info.UsbstorVen;
                info.ProductId = info.UsbstorProd;
                info.ProductRevision = info.UsbstorRev;
                info.QueryMethod = "PnP USBSTOR 回退";
                FinalizeHealthAndFlashStatus(info, parentNode, false);
                return info;
            }

            try
            {
                // 1) PhysicalDrive number & Drive letters & Capacity (No admin needed!)
                int devNumSize = Marshal.SizeOf(typeof(NativeMethods.STORAGE_DEVICE_NUMBER));
                IntPtr devNumPtr = Marshal.AllocHGlobal(devNumSize);
                try
                {
                    ZeroMemory(devNumPtr, devNumSize);
                    uint bytesRet;
                    if (NativeMethods.DeviceIoControl(
                        hDisk,
                        NativeMethods.IOCTL_STORAGE_GET_DEVICE_NUMBER,
                        IntPtr.Zero,
                        0,
                        devNumPtr,
                        (uint)devNumSize,
                        out bytesRet,
                        IntPtr.Zero))
                    {
                        NativeMethods.STORAGE_DEVICE_NUMBER sdn = (NativeMethods.STORAGE_DEVICE_NUMBER)Marshal.PtrToStructure(
                            devNumPtr, typeof(NativeMethods.STORAGE_DEVICE_NUMBER));
                        info.PhysicalDriveNumber = (int)sdn.DeviceNumber;

                        List<string> letters;
                        if (_driveLettersByDiskNum.TryGetValue(info.PhysicalDriveNumber, out letters) && letters.Count > 0)
                        {
                            info.DriveLetters = string.Join(", ", letters.ToArray());
                            QueryVolumesCapacity(letters, info.HealthAndCapacity);
                        }
                        else
                        {
                            info.DriveLetters = "无盘符 (未插卡或未分配分区)";
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(devNumPtr);
                }

                // 2) Check media presence & raw physical capacity (works with desiredAccess = 0)
                QueryPhysicalDiskGeometryAndVerify(hDisk, info.HealthAndCapacity);

                // 3) IOCTL_STORAGE_QUERY_PROPERTY (StorageDeviceProperty = 0)
                int querySize = Marshal.SizeOf(typeof(NativeMethods.STORAGE_PROPERTY_QUERY));
                IntPtr queryPtr = Marshal.AllocHGlobal(querySize);
                const int outSize = 4096;
                IntPtr outPtr = Marshal.AllocHGlobal(outSize);
                try
                {
                    ZeroMemory(queryPtr, querySize);
                    ZeroMemory(outPtr, outSize);

                    NativeMethods.STORAGE_PROPERTY_QUERY query = new NativeMethods.STORAGE_PROPERTY_QUERY();
                    query.PropertyId = 0; // StorageDeviceProperty
                    query.QueryType = 0;  // PropertyStandardQuery
                    Marshal.StructureToPtr(query, queryPtr, false);

                    uint bytesReturned;
                    bool ok = NativeMethods.DeviceIoControl(
                        hDisk,
                        NativeMethods.IOCTL_STORAGE_QUERY_PROPERTY,
                        queryPtr,
                        (uint)querySize,
                        outPtr,
                        (uint)outSize,
                        out bytesReturned,
                        IntPtr.Zero);

                    if (ok && bytesReturned >= 36)
                    {
                        byte[] rawBuf = new byte[bytesReturned];
                        Marshal.Copy(outPtr, rawBuf, 0, (int)bytesReturned);

                        NativeMethods.STORAGE_DEVICE_DESCRIPTOR desc = (NativeMethods.STORAGE_DEVICE_DESCRIPTOR)Marshal.PtrToStructure(
                            outPtr, typeof(NativeMethods.STORAGE_DEVICE_DESCRIPTOR));

                        info.QuerySucceeded = true;
                        info.QueryMethod = "IOCTL_STORAGE_QUERY_PROPERTY (无需管理员权限)";
                        info.DeviceType = desc.DeviceType;
                        info.RemovableMedia = desc.RemovableMedia;
                        info.BusType = FormatBusType(desc.BusType);

                        info.VendorId = ExtractAsciiZ(rawBuf, desc.VendorIdOffset);
                        info.ProductId = ExtractAsciiZ(rawBuf, desc.ProductIdOffset);
                        info.ProductRevision = ExtractAsciiZ(rawBuf, desc.ProductRevisionOffset);
                        info.SerialNumber = ExtractAsciiZ(rawBuf, desc.SerialNumberOffset);

                        if (desc.RawPropertiesLength > 0 && 36 + desc.RawPropertiesLength <= rawBuf.Length)
                        {
                            byte[] rawProps = new byte[desc.RawPropertiesLength];
                            Array.Copy(rawBuf, 36, rawProps, 0, (int)desc.RawPropertiesLength);
                            info.RawInquiryHex = FormatHex(rawProps);
                            info.RawInquiryAscii = FormatPrintableAscii(rawProps);
                        }
                    }
                    else
                    {
                        info.ErrorMessage = string.Format("IOCTL_STORAGE_QUERY_PROPERTY 失败 (Error {0})", Marshal.GetLastWin32Error());
                        info.VendorId = info.UsbstorVen;
                        info.ProductId = info.UsbstorProd;
                        info.ProductRevision = info.UsbstorRev;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(queryPtr);
                    Marshal.FreeHGlobal(outPtr);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(hDisk);
            }

            // 4) Optional elevated queries: Raw SCSI INQUIRY, Predict Failure, SAT ATA IDENTIFY & SMART Health
            bool hadRwAccess = TryElevatedStorageQueries(diskPath, info);

            // 5) Finalize health summary, nominal capacity & flash/NAND info
            FinalizeHealthAndFlashStatus(info, parentNode, hadRwAccess);

            return info;
        }

        private void QueryVolumesCapacity(List<string> letters, StorageHealthAndCapacityInfo hc)
        {
            long totalBytes = 0;
            long freeBytes = 0;
            List<string> labels = new List<string>();
            List<string> formats = new List<string>();

            foreach (string letter in letters)
            {
                try
                {
                    DriveInfo di = new DriveInfo(letter + @"\");
                    if (di.IsReady)
                    {
                        hc.MediaPresent = true;
                        totalBytes += di.TotalSize;
                        freeBytes += di.AvailableFreeSpace;
                        if (!string.IsNullOrEmpty(di.VolumeLabel)) labels.Add(di.VolumeLabel);
                        if (!string.IsNullOrEmpty(di.DriveFormat) && !formats.Contains(di.DriveFormat)) formats.Add(di.DriveFormat);
                    }
                }
                catch
                {
                    // Empty slot or unreadable volume
                }
            }

            if (totalBytes > 0)
            {
                hc.PartitionTotalBytes = totalBytes;
                hc.FreeBytes = freeBytes;
                hc.UsedBytes = Math.Max(0, totalBytes - freeBytes);
                hc.UsedPercent = (double)hc.UsedBytes * 100.0 / (double)totalBytes;
                hc.VolumeLabel = labels.Count > 0 ? string.Join(", ", labels.ToArray()) : "(无卷标)";
                hc.FileSystem = formats.Count > 0 ? string.Join(" / ", formats.ToArray()) : "-";
            }
        }

        private void QueryPhysicalDiskGeometryAndVerify(IntPtr hDisk, StorageHealthAndCapacityInfo hc)
        {
            // Fast non-admin check for media presence
            uint bytesRet;
            if (NativeMethods.DeviceIoControl(
                hDisk,
                NativeMethods.IOCTL_STORAGE_CHECK_VERIFY2,
                IntPtr.Zero,
                0,
                IntPtr.Zero,
                0,
                out bytesRet,
                IntPtr.Zero))
            {
                hc.MediaPresent = true;
            }

            // Query physical geometry (raw bytes even for unformatted cards)
            const int geomBufSize = 256;
            IntPtr geomPtr = Marshal.AllocHGlobal(geomBufSize);
            try
            {
                ZeroMemory(geomPtr, geomBufSize);
                if (NativeMethods.DeviceIoControl(
                    hDisk,
                    NativeMethods.IOCTL_DISK_GET_DRIVE_GEOMETRY_EX,
                    IntPtr.Zero,
                    0,
                    geomPtr,
                    (uint)geomBufSize,
                    out bytesRet,
                    IntPtr.Zero) && bytesRet >= 32)
                {
                    NativeMethods.DISK_GEOMETRY_EX_HEADER geom =
                        (NativeMethods.DISK_GEOMETRY_EX_HEADER)Marshal.PtrToStructure(
                            geomPtr, typeof(NativeMethods.DISK_GEOMETRY_EX_HEADER));
                    if (geom.DiskSize > 0)
                    {
                        hc.MediaPresent = true;
                        hc.PhysicalBytes = geom.DiskSize;
                        hc.BytesPerSector = geom.Geometry.BytesPerSector;
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(geomPtr);
            }
        }

        private bool TryElevatedStorageQueries(string diskPath, ScsiInquiryInfo info)
        {
            try
            {
                IntPtr hRw = NativeMethods.CreateFile(
                    diskPath,
                    NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
                    NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    NativeMethods.OPEN_EXISTING,
                    0,
                    IntPtr.Zero);

                if (hRw == NativeMethods.INVALID_HANDLE_VALUE)
                {
                    return false; // Normal non-admin user: gracefully skip without error
                }

                try
                {
                    // Retry physical geometry if zero-access handle didn't return it
                    if (info.HealthAndCapacity.PhysicalBytes <= 0)
                    {
                        QueryPhysicalDiskGeometryAndVerify(hRw, info.HealthAndCapacity);
                    }

                    // A) Raw SCSI INQUIRY (CDB 0x12)
                    byte[] cdbInq = new byte[16];
                    cdbInq[0] = 0x12;
                    cdbInq[4] = 96;
                    byte[] inqBytes = ExecuteScsiPassThroughIn(hRw, cdbInq, 6, 96);
                    if (inqBytes != null && inqBytes.Length >= 36)
                    {
                        int validLen = Math.Min(inqBytes.Length, 5 + inqBytes[4]);
                        if (validLen < 36) validLen = 36;
                        byte[] trimmed = new byte[validLen];
                        Array.Copy(inqBytes, 0, trimmed, 0, validLen);

                        info.RawInquiryHex = FormatHex(trimmed);
                        info.RawInquiryAscii = FormatPrintableAscii(trimmed);
                        info.QueryMethod = "IOCTL_STORAGE_QUERY_PROPERTY + Raw SCSI INQUIRY (0x12)";

                        if (string.IsNullOrEmpty(info.VendorId))
                            info.VendorId = Encoding.ASCII.GetString(trimmed, 8, 8).Trim();
                        if (string.IsNullOrEmpty(info.ProductId))
                            info.ProductId = Encoding.ASCII.GetString(trimmed, 16, 16).Trim();
                        if (string.IsNullOrEmpty(info.ProductRevision))
                            info.ProductRevision = Encoding.ASCII.GetString(trimmed, 32, 4).Trim();
                    }

                    // B) IOCTL_STORAGE_PREDICT_FAILURE
                    QueryPredictFailure(hRw, info.HealthAndCapacity);

                    // C) SAT ATA PASS-THROUGH(16): IDENTIFY DEVICE (0xEC) & SMART READ DATA (0xB0/0xD0)
                    if (info.HealthAndCapacity.MediaPresent)
                    {
                        QuerySatAtaIdentify(hRw, info.HealthAndCapacity);
                        QuerySatSmartData(hRw, info.HealthAndCapacity);
                    }

                    return true;
                }
                finally
                {
                    NativeMethods.CloseHandle(hRw);
                }
            }
            catch
            {
                return false;
            }
        }

        private void QueryPredictFailure(IntPtr hRw, StorageHealthAndCapacityInfo hc)
        {
            int size = Marshal.SizeOf(typeof(NativeMethods.STORAGE_PREDICT_FAILURE));
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                ZeroMemory(ptr, size);
                uint bytesRet;
                if (NativeMethods.DeviceIoControl(
                    hRw,
                    NativeMethods.IOCTL_STORAGE_PREDICT_FAILURE,
                    IntPtr.Zero,
                    0,
                    ptr,
                    (uint)size,
                    out bytesRet,
                    IntPtr.Zero) && bytesRet >= 4)
                {
                    NativeMethods.STORAGE_PREDICT_FAILURE spf =
                        (NativeMethods.STORAGE_PREDICT_FAILURE)Marshal.PtrToStructure(
                            ptr, typeof(NativeMethods.STORAGE_PREDICT_FAILURE));
                    hc.PredictFailureSupported = true;
                    hc.PredictFailureTriggered = spf.PredictFailure != 0;
                    if (spf.VendorSpecific != null && spf.VendorSpecific.Length >= 362)
                    {
                        ParseSmartAttributesTable(spf.VendorSpecific, hc, "Windows STORAGE_PREDICT_FAILURE SMART");
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        private void QuerySatAtaIdentify(IntPtr hRw, StorageHealthAndCapacityInfo hc)
        {
            byte[] cdb = new byte[16];
            cdb[0] = 0x85; // ATA PASS-THROUGH (16)
            cdb[1] = 0x08; // Protocol: PIO Data-In (4 << 1)
            cdb[2] = 0x0E; // T_DIR=1 (from dev), BYT_BLOK=1, T_LENGTH=2 (sector count)
            cdb[6] = 0x01; // Sector count = 1 (512 bytes)
            cdb[14] = 0xEC; // ATA IDENTIFY DEVICE

            byte[] data = ExecuteScsiPassThroughIn(hRw, cdb, 16, 512);
            if (data == null || data.Length < 512) return;

            string model = ExtractAtaWordSwappedString(data, 27, 20);
            string fw = ExtractAtaWordSwappedString(data, 23, 4);
            string serial = ExtractAtaWordSwappedString(data, 10, 10);

            if (!string.IsNullOrEmpty(model))
            {
                hc.AtaModel = model;
                hc.AtaFirmware = fw;
                hc.AtaSerial = serial;
                ushort rpm = (ushort)(data[217 * 2] | (data[217 * 2 + 1] << 8));
                hc.IsSsd = (rpm == 1);
            }
        }

        private void QuerySatSmartData(IntPtr hRw, StorageHealthAndCapacityInfo hc)
        {
            byte[] cdb = new byte[16];
            cdb[0] = 0x85; // ATA PASS-THROUGH (16)
            cdb[1] = 0x08; // PIO Data-In
            cdb[2] = 0x0E; // T_DIR=1, BYT_BLOK=1, T_LENGTH=2
            cdb[4] = 0xD0; // Feature: SMART READ DATA
            cdb[6] = 0x01; // Sector count = 1
            cdb[10] = 0x4F; // LBA Mid
            cdb[12] = 0xC2; // LBA High
            cdb[14] = 0xB0; // ATA SMART

            byte[] data = ExecuteScsiPassThroughIn(hRw, cdb, 16, 512);
            if (data == null || data.Length < 362) return;

            ParseSmartAttributesTable(data, hc, "SAT ATA PASS-THROUGH(16) SMART");
        }

        private void ParseSmartAttributesTable(byte[] smartBuf, StorageHealthAndCapacityInfo hc, string sourceLabel)
        {
            if (smartBuf == null || smartBuf.Length < 362) return;

            int validAttrCount = 0;
            int foundLifePercent = -1;

            for (int i = 0; i < 30; i++)
            {
                int off = 2 + i * 12;
                byte id = smartBuf[off];
                if (id == 0) continue;

                byte currentVal = smartBuf[off + 3];
                long raw48 =
                    ((long)smartBuf[off + 5]) |
                    ((long)smartBuf[off + 6] << 8) |
                    ((long)smartBuf[off + 7] << 16) |
                    ((long)smartBuf[off + 8] << 24) |
                    ((long)smartBuf[off + 9] << 32) |
                    ((long)smartBuf[off + 10] << 40);

                validAttrCount++;

                switch (id)
                {
                    case 0x05: // Reallocated Sectors Count
                        hc.ReallocatedSectors = raw48 & 0xFFFFFFFF;
                        break;
                    case 0x09: // Power-On Hours
                        hc.PowerOnHours = raw48 & 0xFFFFFF;
                        break;
                    case 0x0C: // Power Cycle Count
                        hc.PowerCycleCount = raw48 & 0xFFFFFFFF;
                        break;
                    case 0xC2: // Temperature Celsius
                    case 0xBE: // Airflow Temperature
                        int temp = smartBuf[off + 5];
                        if (temp > 0 && temp < 115 && hc.TemperatureC == -999)
                        {
                            hc.TemperatureC = temp;
                        }
                        break;
                    case 0xC5: // Current Pending Sector Count
                    case 0xC6: // Uncorrectable Sector Count
                        long bad = raw48 & 0xFFFFFFFF;
                        hc.PendingSectors = hc.PendingSectors < 0 ? bad : (hc.PendingSectors + bad);
                        break;
                    case 0xE7: // SSD Life Left
                    case 0xA9: // Remaining Lifetime Percentage
                        if (currentVal > 0 && currentVal <= 100) foundLifePercent = currentVal;
                        else if (raw48 >= 0 && raw48 <= 100) foundLifePercent = (int)raw48;
                        break;
                    case 0xCA: // Percentage of Rated Lifetime Used
                        if (raw48 >= 0 && raw48 <= 100 && foundLifePercent < 0)
                        {
                            foundLifePercent = 100 - (int)raw48;
                        }
                        break;
                    case 0xE9: // Media Wearout Indicator
                        if (currentVal > 0 && currentVal <= 100 && foundLifePercent < 0)
                        {
                            foundLifePercent = currentVal;
                        }
                        break;
                }
            }

            if (validAttrCount > 0)
            {
                if (foundLifePercent >= 0) hc.HealthPercent = foundLifePercent;
                hc.HealthSourceNote = sourceLabel;
            }
        }

        private byte[] ExecuteScsiPassThroughIn(IntPtr hRw, byte[] cdb, byte cdbLength, int transferLength)
        {
            IntPtr dataBuf = IntPtr.Zero;
            IntPtr sptdPtr = IntPtr.Zero;
            try
            {
                dataBuf = Marshal.AllocHGlobal(transferLength);
                ZeroMemory(dataBuf, transferLength);

                NativeMethods.SCSI_PASS_THROUGH_DIRECT_WITH_BUFFER sptdwb = new NativeMethods.SCSI_PASS_THROUGH_DIRECT_WITH_BUFFER();
                sptdwb.Sptd.Length = (ushort)Marshal.SizeOf(typeof(NativeMethods.SCSI_PASS_THROUGH_DIRECT));
                sptdwb.Sptd.CdbLength = cdbLength;
                sptdwb.Sptd.SenseInfoLength = 32;
                sptdwb.Sptd.DataIn = 1; // SCSI_IOCTL_DATA_IN
                sptdwb.Sptd.DataTransferLength = (uint)transferLength;
                sptdwb.Sptd.TimeOutValue = 5;
                sptdwb.Sptd.DataBuffer = dataBuf;
                sptdwb.Sptd.SenseInfoOffset = (uint)Marshal.OffsetOf(typeof(NativeMethods.SCSI_PASS_THROUGH_DIRECT_WITH_BUFFER), "SenseBuf").ToInt32();
                sptdwb.Sptd.Cdb = new byte[16];
                Array.Copy(cdb, sptdwb.Sptd.Cdb, Math.Min(16, cdb.Length));
                sptdwb.SenseBuf = new byte[32];

                int sptdSize = Marshal.SizeOf(typeof(NativeMethods.SCSI_PASS_THROUGH_DIRECT_WITH_BUFFER));
                sptdPtr = Marshal.AllocHGlobal(sptdSize);
                Marshal.StructureToPtr(sptdwb, sptdPtr, false);

                uint bytesReturned;
                bool ok = NativeMethods.DeviceIoControl(
                    hRw,
                    NativeMethods.IOCTL_SCSI_PASS_THROUGH_DIRECT,
                    sptdPtr,
                    (uint)sptdSize,
                    sptdPtr,
                    (uint)sptdSize,
                    out bytesReturned,
                    IntPtr.Zero);

                if (!ok) return null;

                NativeMethods.SCSI_PASS_THROUGH_DIRECT_WITH_BUFFER outSptd =
                    (NativeMethods.SCSI_PASS_THROUGH_DIRECT_WITH_BUFFER)Marshal.PtrToStructure(
                        sptdPtr, typeof(NativeMethods.SCSI_PASS_THROUGH_DIRECT_WITH_BUFFER));
                if (outSptd.Sptd.ScsiStatus != 0) return null;

                byte[] result = new byte[transferLength];
                Marshal.Copy(dataBuf, result, 0, transferLength);
                return result;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (sptdPtr != IntPtr.Zero) Marshal.FreeHGlobal(sptdPtr);
                if (dataBuf != IntPtr.Zero) Marshal.FreeHGlobal(dataBuf);
            }
        }

        private void FinalizeHealthAndFlashStatus(ScsiInquiryInfo scsi, UsbTreeNode parentNode, bool hadRwAccess)
        {
            StorageHealthAndCapacityInfo hc = scsi.HealthAndCapacity;

            long sizeForNominal = hc.PhysicalBytes > 0 ? hc.PhysicalBytes : hc.PartitionTotalBytes;
            hc.NominalCapacityHint = ChipDatabase.EstimateNominalCapacity(sizeForNominal);

            if (!hc.MediaPresent)
            {
                hc.HealthLevel = "Empty";
                hc.HealthSummary = "未插卡 (空槽位)";
                hc.HealthSourceNote = "当前槽位无存储介质，插入存储卡后自动检测容量与健康状态";
            }
            else if (hc.PredictFailureTriggered)
            {
                hc.HealthLevel = "Bad";
                hc.HealthSummary = "危险：硬件已触发 S.M.A.R.T. 故障预警！";
            }
            else if (hc.HealthPercent >= 0)
            {
                if (hc.HealthPercent >= 80 && (hc.PendingSectors <= 0))
                {
                    hc.HealthLevel = "Good";
                    hc.HealthSummary = string.Format("良好 ({0}%)", hc.HealthPercent);
                }
                else if (hc.HealthPercent >= 40)
                {
                    hc.HealthLevel = "Warning";
                    hc.HealthSummary = string.Format("注意 ({0}%)", hc.HealthPercent);
                }
                else
                {
                    hc.HealthLevel = "Bad";
                    hc.HealthSummary = string.Format("寿命偏低 / 警告 ({0}%)", hc.HealthPercent);
                }
            }
            else if (!string.IsNullOrEmpty(hc.HealthSourceNote))
            {
                if (hc.PendingSectors > 0 || hc.ReallocatedSectors > 0)
                {
                    hc.HealthLevel = "Warning";
                    hc.HealthSummary = string.Format("警告 (重映射={0}, 待映射={1})",
                        Math.Max(0, hc.ReallocatedSectors), Math.Max(0, hc.PendingSectors));
                }
                else
                {
                    hc.HealthLevel = "Good";
                    hc.HealthSummary = "良好 (S.M.A.R.T. 无不良扇区)";
                }
            }
            else if (hc.PredictFailureSupported)
            {
                hc.HealthLevel = "Good";
                hc.HealthSummary = "正常 (未报告故障预警)";
                hc.HealthSourceNote = "IOCTL_STORAGE_PREDICT_FAILURE";
            }
            else if (!hadRwAccess)
            {
                hc.HealthLevel = "Unknown";
                hc.HealthSummary = "已插卡 · 底层 SMART 需管理员权限尝试";
                hc.HealthSourceNote = "普通用户模式下无法发送 SCSI/SAT SMART 透传指令；可点击顶部「以管理员重启」尝试深度读取（注：多数 USBSTOR 读卡器硬件本身不透传 SD 卡 CMD56 健康度）。";
            }
            else
            {
                hc.HealthLevel = "Unknown";
                hc.HealthSummary = "已插卡 · 桥接芯片未透传 S.M.A.R.T. / CMD56";
                hc.HealthSourceNote = "已尝试 SAT SMART 及故障预警查询，该 USBSTOR 读卡器主控未透传底层 SD CMD56 健康度（硬件协议限制，移动 SSD/硬盘盒可正常显示健康度与温度）。";
            }

            ChipDatabase.AnalyzeFlashInfo(scsi, parentNode);
        }

        private static string ExtractAtaWordSwappedString(byte[] data, int startWord, int wordCount)
        {
            StringBuilder sb = new StringBuilder(wordCount * 2);
            for (int i = 0; i < wordCount; i++)
            {
                int idx = (startWord + i) * 2;
                if (idx + 1 >= data.Length) break;
                char hi = (char)data[idx + 1];
                char lo = (char)data[idx];
                if (hi >= 0x20 && hi <= 0x7E) sb.Append(hi);
                if (lo >= 0x20 && lo <= 0x7E) sb.Append(lo);
            }
            return sb.ToString().Trim();
        }

        private void BuildPnpAndDiskCache()
        {
            _pnpByDevInst = new Dictionary<uint, PnpNodeInfo>();
            _pnpByDriverKey = new Dictionary<string, PnpNodeInfo>(StringComparer.OrdinalIgnoreCase);
            _diskInterfaces = new List<DiskInterfaceInfo>();
            _driveLettersByDiskNum = new Dictionary<int, List<string>>();

            // 1. Cache all present PnP devices
            IntPtr allDevs = NativeMethods.SetupDiGetClassDevs(
                IntPtr.Zero,
                null,
                IntPtr.Zero,
                NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_ALLCLASSES);

            if (allDevs != NativeMethods.INVALID_HANDLE_VALUE && allDevs != IntPtr.Zero)
            {
                try
                {
                    uint idx = 0;
                    while (true)
                    {
                        NativeMethods.SP_DEVINFO_DATA devData = new NativeMethods.SP_DEVINFO_DATA();
                        devData.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.SP_DEVINFO_DATA));
                        if (!NativeMethods.SetupDiEnumDeviceInfo(allDevs, idx, ref devData)) break;
                        idx++;

                        PnpNodeInfo info = new PnpNodeInfo();
                        info.DevInst = devData.DevInst;
                        info.InstanceId = GetDeviceInstanceId(allDevs, ref devData);
                        info.DriverKey = GetDeviceRegistryString(allDevs, ref devData, NativeMethods.SPDRP_DRIVER);
                        info.FriendlyName = GetDeviceRegistryString(allDevs, ref devData, NativeMethods.SPDRP_FRIENDLYNAME);
                        info.DeviceDesc = GetDeviceRegistryString(allDevs, ref devData, NativeMethods.SPDRP_DEVICEDESC);
                        info.Service = GetDeviceRegistryString(allDevs, ref devData, NativeMethods.SPDRP_SERVICE);
                        info.LocationInfo = GetDeviceRegistryString(allDevs, ref devData, NativeMethods.SPDRP_LOCATION_INFORMATION);
                        info.HardwareIds = GetDeviceRegistryMultiString(allDevs, ref devData, NativeMethods.SPDRP_HARDWAREID);

                        _pnpByDevInst[info.DevInst] = info;
                        if (!string.IsNullOrEmpty(info.DriverKey) && !_pnpByDriverKey.ContainsKey(info.DriverKey))
                        {
                            _pnpByDriverKey[info.DriverKey] = info;
                        }
                    }
                }
                finally
                {
                    NativeMethods.SetupDiDestroyDeviceInfoList(allDevs);
                }
            }

            // 2. Cache all present GUID_DEVINTERFACE_DISK interfaces
            Guid diskGuid = NativeMethods.GUID_DEVINTERFACE_DISK;
            IntPtr diskSet = NativeMethods.SetupDiGetClassDevs(
                ref diskGuid,
                null,
                IntPtr.Zero,
                NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);

            if (diskSet != NativeMethods.INVALID_HANDLE_VALUE && diskSet != IntPtr.Zero)
            {
                try
                {
                    uint idx = 0;
                    while (true)
                    {
                        NativeMethods.SP_DEVICE_INTERFACE_DATA ifData = new NativeMethods.SP_DEVICE_INTERFACE_DATA();
                        ifData.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.SP_DEVICE_INTERFACE_DATA));
                        if (!NativeMethods.SetupDiEnumDeviceInterfaces(diskSet, IntPtr.Zero, ref diskGuid, idx, ref ifData)) break;
                        idx++;

                        NativeMethods.SP_DEVINFO_DATA devData = new NativeMethods.SP_DEVINFO_DATA();
                        devData.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.SP_DEVINFO_DATA));
                        string path = GetDeviceInterfaceDetailPath(diskSet, ref ifData, ref devData);
                        if (string.IsNullOrEmpty(path)) continue;

                        DiskInterfaceInfo disk = new DiskInterfaceInfo();
                        disk.DevInst = devData.DevInst;
                        disk.DevicePath = path;
                        disk.InstanceId = GetDeviceInstanceId(diskSet, ref devData);
                        disk.HardwareIds = GetDeviceRegistryMultiString(diskSet, ref devData, NativeMethods.SPDRP_HARDWAREID);
                        _diskInterfaces.Add(disk);
                    }
                }
                finally
                {
                    NativeMethods.SetupDiDestroyDeviceInfoList(diskSet);
                }
            }

            // 3. Map Drive Letters -> PhysicalDrive numbers (using desiredAccess = 0, no admin needed!)
            try
            {
                foreach (DriveInfo di in DriveInfo.GetDrives())
                {
                    if (di.DriveType != DriveType.Removable && di.DriveType != DriveType.Fixed) continue;
                    string letter = di.Name.TrimEnd('\\'); // e.g. "E:"
                    IntPtr hVol = NativeMethods.CreateFile(
                        @"\\.\" + letter,
                        0,
                        NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
                        IntPtr.Zero,
                        NativeMethods.OPEN_EXISTING,
                        0,
                        IntPtr.Zero);

                    if (hVol != NativeMethods.INVALID_HANDLE_VALUE)
                    {
                        try
                        {
                            int sdnSize = Marshal.SizeOf(typeof(NativeMethods.STORAGE_DEVICE_NUMBER));
                            IntPtr sdnPtr = Marshal.AllocHGlobal(sdnSize);
                            try
                            {
                                uint ret;
                                if (NativeMethods.DeviceIoControl(
                                    hVol,
                                    NativeMethods.IOCTL_STORAGE_GET_DEVICE_NUMBER,
                                    IntPtr.Zero,
                                    0,
                                    sdnPtr,
                                    (uint)sdnSize,
                                    out ret,
                                    IntPtr.Zero))
                                {
                                    NativeMethods.STORAGE_DEVICE_NUMBER sdn = (NativeMethods.STORAGE_DEVICE_NUMBER)Marshal.PtrToStructure(
                                        sdnPtr, typeof(NativeMethods.STORAGE_DEVICE_NUMBER));
                                    int diskNum = (int)sdn.DeviceNumber;
                                    List<string> list;
                                    if (!_driveLettersByDiskNum.TryGetValue(diskNum, out list))
                                    {
                                        list = new List<string>();
                                        _driveLettersByDiskNum[diskNum] = list;
                                    }
                                    if (!list.Contains(letter)) list.Add(letter);
                                }
                            }
                            finally
                            {
                                Marshal.FreeHGlobal(sdnPtr);
                            }
                        }
                        finally
                        {
                            NativeMethods.CloseHandle(hVol);
                        }
                    }
                }
            }
            catch
            {
                // Ignore drive mapping errors gracefully
            }
        }

        private void CollectDescendants(uint devInst, HashSet<uint> visited)
        {
            if (devInst == 0 || !visited.Add(devInst)) return;

            uint child;
            if (NativeMethods.CM_Get_Child(out child, devInst, 0) == 0 && child != 0)
            {
                CollectDescendants(child, visited);
                uint sibling;
                uint current = child;
                while (NativeMethods.CM_Get_Sibling(out sibling, current, 0) == 0 && sibling != 0)
                {
                    CollectDescendants(sibling, visited);
                    current = sibling;
                }
            }
        }

        private IntPtr OpenDeviceHandleForIoctl(string path)
        {
            IntPtr h = NativeMethods.CreateFile(
                path,
                NativeMethods.GENERIC_WRITE,
                NativeMethods.FILE_SHARE_WRITE | NativeMethods.FILE_SHARE_READ,
                IntPtr.Zero,
                NativeMethods.OPEN_EXISTING,
                0,
                IntPtr.Zero);

            if (h != NativeMethods.INVALID_HANDLE_VALUE) return h;

            h = NativeMethods.CreateFile(
                path,
                NativeMethods.GENERIC_READ,
                NativeMethods.FILE_SHARE_WRITE | NativeMethods.FILE_SHARE_READ,
                IntPtr.Zero,
                NativeMethods.OPEN_EXISTING,
                0,
                IntPtr.Zero);

            if (h != NativeMethods.INVALID_HANDLE_VALUE) return h;

            return NativeMethods.CreateFile(
                path,
                0,
                NativeMethods.FILE_SHARE_WRITE | NativeMethods.FILE_SHARE_READ,
                IntPtr.Zero,
                NativeMethods.OPEN_EXISTING,
                0,
                IntPtr.Zero);
        }

        private string GetRootHubName(IntPtr hHc)
        {
            const int bufSize = 2048;
            IntPtr buf = Marshal.AllocHGlobal(bufSize);
            try
            {
                ZeroMemory(buf, bufSize);
                uint bytesRet;
                bool ok = NativeMethods.DeviceIoControl(
                    hHc,
                    NativeMethods.IOCTL_USB_GET_ROOT_HUB_NAME,
                    buf,
                    (uint)bufSize,
                    buf,
                    (uint)bufSize,
                    out bytesRet,
                    IntPtr.Zero);

                if (!ok || bytesRet < 6) return string.Empty;
                return Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4)) ?? string.Empty;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }

        private string GetExternalHubName(IntPtr hHub, uint portIndex)
        {
            return GetNodeConnectionUnicodeString(hHub, portIndex, NativeMethods.IOCTL_USB_GET_NODE_CONNECTION_NAME);
        }

        private string GetDriverKeyName(IntPtr hHub, uint portIndex)
        {
            return GetNodeConnectionUnicodeString(hHub, portIndex, NativeMethods.IOCTL_USB_GET_NODE_CONNECTION_DRIVERKEY_NAME);
        }

        private string GetNodeConnectionUnicodeString(IntPtr hHub, uint portIndex, uint ioctl)
        {
            const int bufSize = 2048;
            IntPtr buf = Marshal.AllocHGlobal(bufSize);
            try
            {
                ZeroMemory(buf, bufSize);
                Marshal.WriteInt32(buf, 0, (int)portIndex);
                uint bytesRet;
                bool ok = NativeMethods.DeviceIoControl(
                    hHub,
                    ioctl,
                    buf,
                    (uint)bufSize,
                    buf,
                    (uint)bufSize,
                    out bytesRet,
                    IntPtr.Zero);

                if (!ok || bytesRet < 10) return string.Empty;
                return Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 8)) ?? string.Empty;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }

        private string QueryExtendedSpeed(IntPtr hHub, uint portIndex, byte basicSpeed)
        {
            int size = Marshal.SizeOf(typeof(NativeMethods.USB_NODE_CONNECTION_INFORMATION_EX_V2));
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                ZeroMemory(ptr, size);
                NativeMethods.USB_NODE_CONNECTION_INFORMATION_EX_V2 v2 = new NativeMethods.USB_NODE_CONNECTION_INFORMATION_EX_V2();
                v2.ConnectionIndex = portIndex;
                v2.Length = (uint)size;
                v2.SupportedUsbProtocols = 0x07; // USB 1.1 | 2.0 | 3.0
                Marshal.StructureToPtr(v2, ptr, false);

                uint bytesRet;
                if (NativeMethods.DeviceIoControl(
                    hHub,
                    NativeMethods.IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX_V2,
                    ptr,
                    (uint)size,
                    ptr,
                    (uint)size,
                    out bytesRet,
                    IntPtr.Zero))
                {
                    NativeMethods.USB_NODE_CONNECTION_INFORMATION_EX_V2 res =
                        (NativeMethods.USB_NODE_CONNECTION_INFORMATION_EX_V2)Marshal.PtrToStructure(
                            ptr, typeof(NativeMethods.USB_NODE_CONNECTION_INFORMATION_EX_V2));

                    if ((res.Flags & 0x04) != 0) return "SuperSpeedPlus (USB 3.1/3.2, 10Gbps+)";
                    if ((res.Flags & 0x01) != 0) return "SuperSpeed (USB 3.0, 5Gbps)";
                }
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }

            switch (basicSpeed)
            {
                case 0: return "Low-Speed (USB 1.0, 1.5 Mbps)";
                case 1: return "Full-Speed (USB 1.1, 12 Mbps)";
                case 2: return "High-Speed (USB 2.0, 480 Mbps)";
                case 3: return "SuperSpeed (USB 3.0, 5 Gbps)";
                default: return "Unknown (" + basicSpeed + ")";
            }
        }

        private ushort QueryFirstLanguageId(IntPtr hHub, uint portIndex)
        {
            byte[] data = QueryRawDescriptor(hHub, portIndex, NativeMethods.USB_STRING_DESCRIPTOR_TYPE, 0, 0, 255);
            if (data != null && data.Length >= 4 && data[1] == NativeMethods.USB_STRING_DESCRIPTOR_TYPE)
            {
                ushort lang = (ushort)(data[2] | (data[3] << 8));
                if (lang != 0) return lang;
            }
            return 0x0409; // Fallback en-US
        }

        private string QueryStringDescriptor(IntPtr hHub, uint portIndex, byte index, ushort langId)
        {
            if (index == 0) return string.Empty;
            byte[] data = QueryRawDescriptor(hHub, portIndex, NativeMethods.USB_STRING_DESCRIPTOR_TYPE, index, langId, 255);
            if ((data == null || data.Length < 4) && langId != 0x0409)
            {
                data = QueryRawDescriptor(hHub, portIndex, NativeMethods.USB_STRING_DESCRIPTOR_TYPE, index, 0x0409, 255);
            }
            if (data == null || data.Length < 4 || data[1] != NativeMethods.USB_STRING_DESCRIPTOR_TYPE)
            {
                return string.Empty;
            }

            int strByteLen = Math.Min((int)data[0] - 2, data.Length - 2);
            if (strByteLen <= 0) return string.Empty;
            if ((strByteLen & 1) == 1) strByteLen--;

            string s = Encoding.Unicode.GetString(data, 2, strByteLen);
            return SanitizeCleanString(s);
        }

        private void QueryConfigurationDescriptor(IntPtr hHub, uint portIndex, UsbDeviceDescriptorInfo d)
        {
            byte[] data = QueryRawDescriptor(hHub, portIndex, NativeMethods.USB_CONFIGURATION_DESCRIPTOR_TYPE, 0, 0, 1024);
            if (data == null || data.Length < 9 || data[1] != NativeMethods.USB_CONFIGURATION_DESCRIPTOR_TYPE)
            {
                return;
            }

            int totalLen = data[2] | (data[3] << 8);
            int limit = Math.Min(data.Length, totalLen);

            byte maxPowerRaw = data[8];
            d.MaxPowerMa = d.BcdUsb >= 0x0300 ? maxPowerRaw * 8 : maxPowerRaw * 2;

            UsbInterfaceInfo currentIface = null;
            int pos = 0;
            while (pos + 2 <= limit)
            {
                byte bLen = data[pos];
                byte bType = data[pos + 1];
                if (bLen < 2 || pos + bLen > limit) break;

                if (bType == NativeMethods.USB_INTERFACE_DESCRIPTOR_TYPE && bLen >= 9)
                {
                    currentIface = new UsbInterfaceInfo();
                    currentIface.InterfaceNumber = data[pos + 2];
                    currentIface.AlternateSetting = data[pos + 3];
                    currentIface.NumEndpoints = data[pos + 4];
                    currentIface.InterfaceClass = data[pos + 5];
                    currentIface.InterfaceSubClass = data[pos + 6];
                    currentIface.InterfaceProtocol = data[pos + 7];
                    d.Interfaces.Add(currentIface);
                }
                else if (bType == NativeMethods.USB_ENDPOINT_DESCRIPTOR_TYPE && bLen >= 7 && currentIface != null)
                {
                    UsbEndpointInfo ep = new UsbEndpointInfo();
                    ep.EndpointAddress = data[pos + 2];
                    ep.Attributes = data[pos + 3];
                    ep.MaxPacketSize = (ushort)(data[pos + 4] | (data[pos + 5] << 8));
                    ep.Interval = data[pos + 6];
                    currentIface.Endpoints.Add(ep);
                }

                pos += bLen;
            }
        }

        private byte[] QueryRawDescriptor(IntPtr hHub, uint portIndex, byte descType, byte descIndex, ushort langId, ushort dataLength)
        {
            int headerSize = Marshal.SizeOf(typeof(NativeMethods.USB_DESCRIPTOR_REQUEST)); // 12 bytes
            int totalSize = headerSize + dataLength;
            IntPtr buf = Marshal.AllocHGlobal(totalSize);
            try
            {
                ZeroMemory(buf, totalSize);

                NativeMethods.USB_DESCRIPTOR_REQUEST req = new NativeMethods.USB_DESCRIPTOR_REQUEST();
                req.ConnectionIndex = portIndex;
                req.SetupPacket.bmRequest = 0x80;
                req.SetupPacket.bRequest = 0x06; // GET_DESCRIPTOR
                req.SetupPacket.wValue = (ushort)((descType << 8) | descIndex);
                req.SetupPacket.wIndex = langId;
                req.SetupPacket.wLength = dataLength;
                Marshal.StructureToPtr(req, buf, false);

                uint bytesRet;
                bool ok = NativeMethods.DeviceIoControl(
                    hHub,
                    NativeMethods.IOCTL_USB_GET_DESCRIPTOR_FROM_NODE_CONNECTION,
                    buf,
                    (uint)totalSize,
                    buf,
                    (uint)totalSize,
                    out bytesRet,
                    IntPtr.Zero);

                if (!ok || bytesRet <= (uint)headerSize) return null;

                int payloadLen = (int)bytesRet - headerSize;
                byte[] payload = new byte[payloadLen];
                Marshal.Copy(new IntPtr(buf.ToInt64() + headerSize), payload, 0, payloadLen);
                return payload;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }

        private static void ParseUsbstorIdentifiers(string instanceId, string hardwareIds, ScsiInquiryInfo scsi)
        {
            string source = (instanceId ?? "") + "\n" + (hardwareIds ?? "");
            Match mVen = Regex.Match(source, @"VEN_([^&\\\r\n]+)", RegexOptions.IgnoreCase);
            Match mProd = Regex.Match(source, @"PROD_([^&\\\r\n]+)", RegexOptions.IgnoreCase);
            Match mRev = Regex.Match(source, @"REV_([^&\\\r\n]+)", RegexOptions.IgnoreCase);

            if (mVen.Success) scsi.UsbstorVen = mVen.Groups[1].Value.Replace('_', ' ').Trim();
            if (mProd.Success) scsi.UsbstorProd = mProd.Groups[1].Value.Replace('_', ' ').Trim();
            if (mRev.Success) scsi.UsbstorRev = mRev.Groups[1].Value.Replace('_', ' ').Trim();
        }

        private static string GetDeviceInterfaceDetailPath(
            IntPtr devInfoSet,
            ref NativeMethods.SP_DEVICE_INTERFACE_DATA ifData,
            ref NativeMethods.SP_DEVINFO_DATA devInfoData)
        {
            uint reqSize;
            NativeMethods.SetupDiGetDeviceInterfaceDetail(devInfoSet, ref ifData, IntPtr.Zero, 0, out reqSize, ref devInfoData);
            if (reqSize == 0) return string.Empty;

            IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
            try
            {
                ZeroMemory(detailBuf, (int)reqSize);
                // SP_DEVICE_INTERFACE_DETAIL_DATAW.cbSize is 8 on 64-bit, 6 on 32-bit
                int cbSize = IntPtr.Size == 8 ? 8 : 6;
                Marshal.WriteInt32(detailBuf, 0, cbSize);

                if (!NativeMethods.SetupDiGetDeviceInterfaceDetail(
                    devInfoSet,
                    ref ifData,
                    detailBuf,
                    reqSize,
                    out reqSize,
                    ref devInfoData))
                {
                    return string.Empty;
                }

                return Marshal.PtrToStringUni(new IntPtr(detailBuf.ToInt64() + 4)) ?? string.Empty;
            }
            finally
            {
                Marshal.FreeHGlobal(detailBuf);
            }
        }

        private static string GetDeviceRegistryString(IntPtr devInfoSet, ref NativeMethods.SP_DEVINFO_DATA devInfoData, uint prop)
        {
            uint regType;
            uint reqSize;
            NativeMethods.SetupDiGetDeviceRegistryProperty(devInfoSet, ref devInfoData, prop, out regType, null, 0, out reqSize);
            if (reqSize == 0) return string.Empty;

            byte[] buf = new byte[reqSize];
            if (!NativeMethods.SetupDiGetDeviceRegistryProperty(devInfoSet, ref devInfoData, prop, out regType, buf, reqSize, out reqSize))
            {
                return string.Empty;
            }
            return SanitizeCleanString(Encoding.Unicode.GetString(buf));
        }

        private static string GetDeviceRegistryMultiString(IntPtr devInfoSet, ref NativeMethods.SP_DEVINFO_DATA devInfoData, uint prop)
        {
            uint regType;
            uint reqSize;
            NativeMethods.SetupDiGetDeviceRegistryProperty(devInfoSet, ref devInfoData, prop, out regType, null, 0, out reqSize);
            if (reqSize == 0) return string.Empty;

            byte[] buf = new byte[reqSize];
            if (!NativeMethods.SetupDiGetDeviceRegistryProperty(devInfoSet, ref devInfoData, prop, out regType, buf, reqSize, out reqSize))
            {
                return string.Empty;
            }
            string raw = Encoding.Unicode.GetString(buf);
            string[] parts = raw.Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(" | ", parts);
        }

        private static string GetDeviceInstanceId(IntPtr devInfoSet, ref NativeMethods.SP_DEVINFO_DATA devInfoData)
        {
            uint reqSize;
            StringBuilder sb = new StringBuilder(512);
            if (NativeMethods.SetupDiGetDeviceInstanceId(devInfoSet, ref devInfoData, sb, (uint)sb.Capacity, out reqSize))
            {
                return sb.ToString();
            }
            return string.Empty;
        }

        private static string ExtractAsciiZ(byte[] buf, uint offset)
        {
            if (offset == 0 || offset >= (uint)buf.Length) return string.Empty;
            int end = (int)offset;
            while (end < buf.Length && buf[end] != 0) end++;
            int len = end - (int)offset;
            if (len <= 0) return string.Empty;
            string s = Encoding.UTF8.GetString(buf, (int)offset, len);
            return SanitizeCleanString(s);
        }

        private static string SanitizeCleanString(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\0') break;
                if (c >= 0x20 || c == '\t')
                {
                    sb.Append(c);
                }
            }
            return sb.ToString().Trim();
        }

        private static string FormatHex(byte[] data)
        {
            if (data == null || data.Length == 0) return string.Empty;
            StringBuilder sb = new StringBuilder(data.Length * 3);
            for (int i = 0; i < data.Length; i++)
            {
                if (i > 0) sb.Append((i % 16 == 0) ? "\r\n" : " ");
                sb.AppendFormat("{0:X2}", data[i]);
            }
            return sb.ToString();
        }

        private static string FormatPrintableAscii(byte[] data)
        {
            if (data == null || data.Length == 0) return string.Empty;
            StringBuilder sb = new StringBuilder(data.Length);
            for (int i = 0; i < data.Length; i++)
            {
                byte b = data[i];
                sb.Append(b >= 0x20 && b <= 0x7E ? (char)b : '.');
            }
            return sb.ToString();
        }

        private static string FormatConnectionStatus(uint status)
        {
            switch (status)
            {
                case 0: return "NoDeviceConnected";
                case 1: return "DeviceConnected (已连接)";
                case 2: return "DeviceFailedEnumeration (枚举失败)";
                case 3: return "DeviceGeneralFailure";
                case 4: return "DeviceCausedOvercurrent (过流保护)";
                case 5: return "DeviceNotEnoughPower (供电不足)";
                case 6: return "DeviceNotEnoughBandwidth (带宽不足)";
                case 7: return "DeviceHubNestedTooDeeply (Hub 层级过深)";
                case 8: return "DeviceInLegacyHub";
                case 9: return "DeviceEnumerating (正在枚举)";
                case 10: return "DeviceReset (重置中)";
                default: return "Status " + status;
            }
        }

        private static string FormatBusType(uint busType)
        {
            switch (busType)
            {
                case 0x01: return "SCSI";
                case 0x02: return "ATAPI";
                case 0x03: return "ATA";
                case 0x07: return "USB (0x07)";
                case 0x0B: return "SATA";
                case 0x0C: return "SD";
                case 0x0D: return "MMC";
                case 0x11: return "NVMe";
                default: return string.Format("BusType 0x{0:X2}", busType);
            }
        }

        private static void ZeroMemory(IntPtr ptr, int size)
        {
            byte[] zeros = new byte[size];
            Marshal.Copy(zeros, 0, ptr, size);
        }
    }
}
