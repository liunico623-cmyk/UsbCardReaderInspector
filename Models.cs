using System;
using System.Collections.Generic;

namespace UsbCardReaderInspector
{
    public enum UsbNodeKind
    {
        Computer,
        HostController,
        RootHub,
        ExternalHub,
        Device,
        EmptyPort
    }

    public class UsbEndpointInfo
    {
        public byte EndpointAddress { get; set; }
        public byte Attributes { get; set; }
        public ushort MaxPacketSize { get; set; }
        public byte Interval { get; set; }

        public string Direction
        {
            get { return (EndpointAddress & 0x80) != 0 ? "IN" : "OUT"; }
        }

        public string TransferType
        {
            get
            {
                switch (Attributes & 0x03)
                {
                    case 0: return "Control";
                    case 1: return "Isochronous";
                    case 2: return "Bulk";
                    case 3: return "Interrupt";
                    default: return "Unknown";
                }
            }
        }
    }

    public class UsbInterfaceInfo
    {
        public byte InterfaceNumber { get; set; }
        public byte AlternateSetting { get; set; }
        public byte NumEndpoints { get; set; }
        public byte InterfaceClass { get; set; }
        public byte InterfaceSubClass { get; set; }
        public byte InterfaceProtocol { get; set; }
        public List<UsbEndpointInfo> Endpoints { get; set; }

        public UsbInterfaceInfo()
        {
            Endpoints = new List<UsbEndpointInfo>();
        }

        public bool IsMassStorage
        {
            get { return InterfaceClass == 0x08; }
        }

        public string TransportDescription
        {
            get
            {
                if (InterfaceClass == 0x08)
                {
                    if (InterfaceProtocol == 0x50) return "Bulk-Only Transport (BOT)";
                    if (InterfaceProtocol == 0x62) return "USB Attached SCSI Protocol (UASP)";
                    if (InterfaceProtocol == 0x00) return "CBI (with command completion interrupt)";
                    if (InterfaceProtocol == 0x01) return "CBI (no command completion interrupt)";
                }
                return string.Empty;
            }
        }
    }

    public class UsbDeviceDescriptorInfo
    {
        public bool HasDescriptor { get; set; }
        public ushort BcdUsb { get; set; }
        public byte DeviceClass { get; set; }
        public byte DeviceSubClass { get; set; }
        public byte DeviceProtocol { get; set; }
        public byte MaxPacketSize0 { get; set; }
        public ushort VendorId { get; set; }
        public ushort ProductId { get; set; }
        public ushort BcdDevice { get; set; }
        public byte ManufacturerIndex { get; set; }
        public byte ProductIndex { get; set; }
        public byte SerialNumberIndex { get; set; }
        public byte NumConfigurations { get; set; }

        public string ManufacturerString { get; set; }
        public string ProductString { get; set; }
        public string SerialNumberString { get; set; }
        public ushort LanguageId { get; set; }

        public byte CurrentConfigurationValue { get; set; }
        public ushort DeviceAddress { get; set; }
        public uint NumberOfOpenPipes { get; set; }
        public string ConnectionSpeedText { get; set; }
        public string ConnectionStatusText { get; set; }
        public int MaxPowerMa { get; set; }
        public List<UsbInterfaceInfo> Interfaces { get; set; }

        public UsbDeviceDescriptorInfo()
        {
            ManufacturerString = string.Empty;
            ProductString = string.Empty;
            SerialNumberString = string.Empty;
            ConnectionSpeedText = string.Empty;
            ConnectionStatusText = string.Empty;
            Interfaces = new List<UsbInterfaceInfo>();
        }

        public string VidHex
        {
            get { return HasDescriptor ? VendorId.ToString("X4") : string.Empty; }
        }

        public string PidHex
        {
            get { return HasDescriptor ? ProductId.ToString("X4") : string.Empty; }
        }

        public string BcdUsbFormatted
        {
            get
            {
                if (!HasDescriptor) return "-";
                int major = (((BcdUsb >> 12) & 0x0F) * 10) + ((BcdUsb >> 8) & 0x0F);
                int minorHigh = (BcdUsb >> 4) & 0x0F;
                int minorLow = BcdUsb & 0x0F;
                return minorLow == 0
                    ? string.Format("{0}.{1} (0x{2:X4})", major, minorHigh, BcdUsb)
                    : string.Format("{0}.{1}{2} (0x{3:X4})", major, minorHigh, minorLow, BcdUsb);
            }
        }

        public string BcdDeviceFormatted
        {
            get
            {
                if (!HasDescriptor) return "-";
                int major = (((BcdDevice >> 12) & 0x0F) * 10) + ((BcdDevice >> 8) & 0x0F);
                int minorHigh = (BcdDevice >> 4) & 0x0F;
                int minorLow = BcdDevice & 0x0F;
                return string.Format("{0}.{1}{2} (0x{3:X4})", major, minorHigh, minorLow, BcdDevice);
            }
        }
    }

    public class StorageHealthAndCapacityInfo
    {
        public bool MediaPresent { get; set; }
        public long PhysicalBytes { get; set; }
        public uint BytesPerSector { get; set; }
        public string VolumeLabel { get; set; }
        public string FileSystem { get; set; }
        public long PartitionTotalBytes { get; set; }
        public long FreeBytes { get; set; }
        public long UsedBytes { get; set; }
        public double UsedPercent { get; set; }
        public string NominalCapacityHint { get; set; }

        public string HealthSummary { get; set; }
        public string HealthLevel { get; set; } // "Good", "Warning", "Bad", "Empty", "Unknown"
        public int HealthPercent { get; set; }  // -1 if unavailable
        public int TemperatureC { get; set; }   // -999 if unavailable
        public long PowerOnHours { get; set; }  // -1 if unavailable
        public long PowerCycleCount { get; set; } // -1 if unavailable
        public long ReallocatedSectors { get; set; } // -1 if unavailable
        public long PendingSectors { get; set; } // -1 if unavailable
        public bool PredictFailureSupported { get; set; }
        public bool PredictFailureTriggered { get; set; }
        public string HealthSourceNote { get; set; }

        public string FlashSummary { get; set; }
        public string FlashDetailNote { get; set; }
        public string AtaModel { get; set; }
        public string AtaFirmware { get; set; }
        public string AtaSerial { get; set; }
        public bool IsSsd { get; set; }

        public StorageHealthAndCapacityInfo()
        {
            VolumeLabel = string.Empty;
            FileSystem = string.Empty;
            NominalCapacityHint = string.Empty;
            HealthSummary = "未检测";
            HealthLevel = "Unknown";
            HealthPercent = -1;
            TemperatureC = -999;
            PowerOnHours = -1;
            PowerCycleCount = -1;
            ReallocatedSectors = -1;
            PendingSectors = -1;
            HealthSourceNote = string.Empty;
            FlashSummary = "暂无法直接读取裸片颗粒 ID";
            FlashDetailNote = string.Empty;
            AtaModel = string.Empty;
            AtaFirmware = string.Empty;
            AtaSerial = string.Empty;
        }
    }

    public class ScsiInquiryInfo
    {
        public string DiskDevicePath { get; set; }
        public string PnpInstanceId { get; set; }
        public string HardwareId { get; set; }
        public int PhysicalDriveNumber { get; set; }
        public string DriveLetters { get; set; }
        public bool QuerySucceeded { get; set; }
        public string QueryMethod { get; set; }
        public string ErrorMessage { get; set; }

        public string VendorId { get; set; }
        public string ProductId { get; set; }
        public string ProductRevision { get; set; }
        public string SerialNumber { get; set; }
        public bool RemovableMedia { get; set; }
        public string BusType { get; set; }
        public byte DeviceType { get; set; }

        public string UsbstorVen { get; set; }
        public string UsbstorProd { get; set; }
        public string UsbstorRev { get; set; }

        public string RawInquiryHex { get; set; }
        public string RawInquiryAscii { get; set; }

        public StorageHealthAndCapacityInfo HealthAndCapacity { get; set; }

        public ScsiInquiryInfo()
        {
            PhysicalDriveNumber = -1;
            DiskDevicePath = string.Empty;
            PnpInstanceId = string.Empty;
            HardwareId = string.Empty;
            DriveLetters = string.Empty;
            QueryMethod = string.Empty;
            ErrorMessage = string.Empty;
            VendorId = string.Empty;
            ProductId = string.Empty;
            ProductRevision = string.Empty;
            SerialNumber = string.Empty;
            BusType = string.Empty;
            UsbstorVen = string.Empty;
            UsbstorProd = string.Empty;
            UsbstorRev = string.Empty;
            RawInquiryHex = string.Empty;
            RawInquiryAscii = string.Empty;
            HealthAndCapacity = new StorageHealthAndCapacityInfo();
        }
    }

    public class ChipGuessResult
    {
        public string BrandName { get; set; }
        public string SuspectedModel { get; set; }
        public string CategoryBadge { get; set; }
        public string Evidence { get; set; }
        public bool IsCardReaderLikely { get; set; }
        public bool IsKnownControllerVendor { get; set; }

        public ChipGuessResult()
        {
            BrandName = "未知主控厂商";
            SuspectedModel = "未能直接识别具体芯片型号";
            CategoryBadge = "USB 设备";
            Evidence = string.Empty;
        }
    }

    public class UsbTreeNode
    {
        public string UniqueKey { get; set; }
        public UsbNodeKind Kind { get; set; }
        public int PortNumber { get; set; }
        public int NumberOfPorts { get; set; }
        public string DisplayName { get; set; }
        public string SubLabel { get; set; }
        public string HubName { get; set; }
        public string DriverKeyName { get; set; }
        public string PnpInstanceId { get; set; }
        public string PnpFriendlyName { get; set; }
        public string PnpDeviceDesc { get; set; }
        public string PnpService { get; set; }
        public string PnpLocation { get; set; }
        public string AccessWarning { get; set; }

        public bool IsMassStorageOrReader { get; set; }
        public bool IsNewlyArrived { get; set; }

        public UsbDeviceDescriptorInfo Descriptor { get; set; }
        public List<ScsiInquiryInfo> ScsiDevices { get; set; }
        public ChipGuessResult ChipGuess { get; set; }
        public List<UsbTreeNode> Children { get; set; }
        public UsbTreeNode Parent { get; set; }

        public UsbTreeNode()
        {
            UniqueKey = string.Empty;
            DisplayName = string.Empty;
            SubLabel = string.Empty;
            HubName = string.Empty;
            DriverKeyName = string.Empty;
            PnpInstanceId = string.Empty;
            PnpFriendlyName = string.Empty;
            PnpDeviceDesc = string.Empty;
            PnpService = string.Empty;
            PnpLocation = string.Empty;
            AccessWarning = string.Empty;
            Descriptor = new UsbDeviceDescriptorInfo();
            ScsiDevices = new List<ScsiInquiryInfo>();
            ChipGuess = new ChipGuessResult();
            Children = new List<UsbTreeNode>();
        }
    }
}
