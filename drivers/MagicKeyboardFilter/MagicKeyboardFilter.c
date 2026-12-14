#include <ntddk.h>
#include <wdf.h>
#include <kbdmou.h>

#define MAGIC_KEYBOARD_MAX_RULES 32
#define IOCTL_MAGIC_KEYBOARD_SET_MAP CTL_CODE(FILE_DEVICE_UNKNOWN, 0x820, METHOD_BUFFERED, FILE_WRITE_DATA)

typedef struct _MAGIC_KEY_MAP_RULE {
    USHORT SourceMakeCode;
    USHORT DestinationMakeCode;
    USHORT SourceFlags;
    USHORT DestinationFlags;
} MAGIC_KEY_MAP_RULE, *PMAGIC_KEY_MAP_RULE;

typedef struct _MAGIC_KEY_MAP_CONFIG {
    ULONG Version;
    ULONG Count;
    MAGIC_KEY_MAP_RULE Rules[MAGIC_KEYBOARD_MAX_RULES];
} MAGIC_KEY_MAP_CONFIG, *PMAGIC_KEY_MAP_CONFIG;

typedef struct _DEVICE_CONTEXT {
    CONNECT_DATA UpperConnectData;
} DEVICE_CONTEXT, *PDEVICE_CONTEXT;

typedef struct _DRIVER_CONTEXT {
    WDFSPINLOCK Lock;
    WDFDEVICE ControlDevice;
    ULONG RuleCount;
    MAGIC_KEY_MAP_RULE Rules[MAGIC_KEYBOARD_MAX_RULES];
} DRIVER_CONTEXT, *PDRIVER_CONTEXT;

WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(DEVICE_CONTEXT, DeviceGetContext);
WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(DRIVER_CONTEXT, DriverGetContext);

DRIVER_INITIALIZE DriverEntry;
EVT_WDF_DRIVER_DEVICE_ADD MagicEvtDeviceAdd;
EVT_WDF_IO_QUEUE_IO_INTERNAL_DEVICE_CONTROL MagicEvtIoInternalDeviceControl;
EVT_WDF_IO_QUEUE_IO_DEVICE_CONTROL MagicEvtControlDeviceIoDeviceControl;
VOID
MagicKeyboardServiceCallback(
    _In_ PDEVICE_OBJECT DeviceObject,
    _In_ PKEYBOARD_INPUT_DATA InputDataStart,
    _In_ PKEYBOARD_INPUT_DATA InputDataEnd,
    _Inout_ PULONG InputDataConsumed
);

static NTSTATUS
MagicCreateControlDevice(_In_ WDFDRIVER Driver)
{
    PDRIVER_CONTEXT driverContext = DriverGetContext(Driver);
    PWDFDEVICE_INIT deviceInit;
    WDFDEVICE controlDevice;
    WDF_OBJECT_ATTRIBUTES attributes;
    WDF_IO_QUEUE_CONFIG queueConfig;
    UNICODE_STRING deviceName;
    UNICODE_STRING symbolicLink;
    UNICODE_STRING sddl;
    NTSTATUS status;

    RtlInitUnicodeString(&sddl, L"D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGW;;;AU)");
    deviceInit = WdfControlDeviceInitAllocate(Driver, &sddl);
    if (deviceInit == NULL)
        return STATUS_INSUFFICIENT_RESOURCES;

    RtlInitUnicodeString(&deviceName, L"\\Device\\MagicControlA1644");
    status = WdfDeviceInitAssignName(deviceInit, &deviceName);
    if (!NT_SUCCESS(status)) {
        WdfDeviceInitFree(deviceInit);
        return status;
    }

    WdfDeviceInitSetDeviceType(deviceInit, FILE_DEVICE_UNKNOWN);
    WDF_OBJECT_ATTRIBUTES_INIT(&attributes);
    status = WdfDeviceCreate(&deviceInit, &attributes, &controlDevice);
    if (!NT_SUCCESS(status)) {
        if (deviceInit != NULL)
            WdfDeviceInitFree(deviceInit);
        return status;
    }

    RtlInitUnicodeString(&symbolicLink, L"\\DosDevices\\MagicControlA1644");
    status = WdfDeviceCreateSymbolicLink(controlDevice, &symbolicLink);
    if (!NT_SUCCESS(status))
        return status;

    WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(&queueConfig, WdfIoQueueDispatchParallel);
    queueConfig.EvtIoDeviceControl = MagicEvtControlDeviceIoDeviceControl;
    status = WdfIoQueueCreate(controlDevice, &queueConfig, WDF_NO_OBJECT_ATTRIBUTES, WDF_NO_HANDLE);
    if (!NT_SUCCESS(status))
        return status;

    driverContext->ControlDevice = controlDevice;
    WdfControlFinishInitializing(controlDevice);
    return STATUS_SUCCESS;
}

NTSTATUS
DriverEntry(
    _In_ PDRIVER_OBJECT DriverObject,
    _In_ PUNICODE_STRING RegistryPath
)
{
    WDF_DRIVER_CONFIG config;
    WDF_OBJECT_ATTRIBUTES attributes;
    WDFDRIVER driver;
    PDRIVER_CONTEXT driverContext;
    NTSTATUS status;

    WDF_DRIVER_CONFIG_INIT(&config, MagicEvtDeviceAdd);
    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attributes, DRIVER_CONTEXT);
    status = WdfDriverCreate(
        DriverObject, RegistryPath, &attributes, &config, &driver);
    if (!NT_SUCCESS(status))
        return status;

    driverContext = DriverGetContext(driver);
    RtlZeroMemory(driverContext, sizeof(*driverContext));
    status = WdfSpinLockCreate(WDF_NO_OBJECT_ATTRIBUTES, &driverContext->Lock);
    if (!NT_SUCCESS(status))
        return status;

    return MagicCreateControlDevice(driver);
}

NTSTATUS
MagicEvtDeviceAdd(
    _In_ WDFDRIVER Driver,
    _Inout_ PWDFDEVICE_INIT DeviceInit
)
{
    WDFDEVICE device;
    WDF_OBJECT_ATTRIBUTES attributes;
    WDF_IO_QUEUE_CONFIG queueConfig;
    NTSTATUS status;

    UNREFERENCED_PARAMETER(Driver);
    WdfFdoInitSetFilter(DeviceInit);
    WdfDeviceInitSetDeviceType(DeviceInit, FILE_DEVICE_KEYBOARD);
    WdfDeviceInitSetCharacteristics(DeviceInit, FILE_DEVICE_SECURE_OPEN, TRUE);

    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attributes, DEVICE_CONTEXT);
    status = WdfDeviceCreate(&DeviceInit, &attributes, &device);
    if (!NT_SUCCESS(status))
        return status;

    RtlZeroMemory(DeviceGetContext(device), sizeof(DEVICE_CONTEXT));
    WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(&queueConfig, WdfIoQueueDispatchParallel);
    queueConfig.EvtIoInternalDeviceControl = MagicEvtIoInternalDeviceControl;
    return WdfIoQueueCreate(device, &queueConfig, WDF_NO_OBJECT_ATTRIBUTES, WDF_NO_HANDLE);
}

VOID
MagicEvtIoInternalDeviceControl(
    _In_ WDFQUEUE Queue,
    _In_ WDFREQUEST Request,
    _In_ size_t OutputBufferLength,
    _In_ size_t InputBufferLength,
    _In_ ULONG IoControlCode
)
{
    WDFDEVICE device = WdfIoQueueGetDevice(Queue);
    PDEVICE_CONTEXT context = DeviceGetContext(device);
    NTSTATUS status;

    UNREFERENCED_PARAMETER(OutputBufferLength);
    UNREFERENCED_PARAMETER(InputBufferLength);

    if (IoControlCode == IOCTL_INTERNAL_KEYBOARD_CONNECT) {
        CONNECT_DATA* connectData = NULL;
        size_t length = 0;

        if (context->UpperConnectData.ClassService != NULL) {
            WdfRequestComplete(Request, STATUS_SHARING_VIOLATION);
            return;
        }

        status = WdfRequestRetrieveInputBuffer(
            Request, sizeof(CONNECT_DATA), (PVOID*)&connectData, &length);
        if (!NT_SUCCESS(status)) {
            WdfRequestComplete(Request, status);
            return;
        }

        context->UpperConnectData = *connectData;
        connectData->ClassDeviceObject = WdfDeviceWdmGetDeviceObject(device);
#pragma warning(disable: 4152)
        connectData->ClassService = MagicKeyboardServiceCallback;
#pragma warning(default: 4152)
    }

    WdfRequestFormatRequestUsingCurrentType(Request);
    if (!WdfRequestSend(Request, WdfDeviceGetIoTarget(device), WDF_NO_SEND_OPTIONS))
        WdfRequestComplete(Request, WdfRequestGetStatus(Request));
}

VOID
MagicEvtControlDeviceIoDeviceControl(
    _In_ WDFQUEUE Queue,
    _In_ WDFREQUEST Request,
    _In_ size_t OutputBufferLength,
    _In_ size_t InputBufferLength,
    _In_ ULONG IoControlCode
)
{
    WDFDEVICE controlDevice = WdfIoQueueGetDevice(Queue);
    WDFDRIVER driver = WdfDeviceGetDriver(controlDevice);
    PDRIVER_CONTEXT driverContext = DriverGetContext(driver);
    PMAGIC_KEY_MAP_CONFIG config = NULL;
    size_t bufferLength = 0;
    NTSTATUS status;
    ULONG index;

    UNREFERENCED_PARAMETER(OutputBufferLength);

    if (IoControlCode != IOCTL_MAGIC_KEYBOARD_SET_MAP) {
        WdfRequestComplete(Request, STATUS_INVALID_DEVICE_REQUEST);
        return;
    }

    if (InputBufferLength != sizeof(MAGIC_KEY_MAP_CONFIG)) {
        WdfRequestComplete(Request, STATUS_INFO_LENGTH_MISMATCH);
        return;
    }

    status = WdfRequestRetrieveInputBuffer(
        Request, sizeof(MAGIC_KEY_MAP_CONFIG), (PVOID*)&config, &bufferLength);
    if (!NT_SUCCESS(status)) {
        WdfRequestComplete(Request, status);
        return;
    }

    if (config->Version != 1 || config->Count > MAGIC_KEYBOARD_MAX_RULES) {
        WdfRequestComplete(Request, STATUS_INVALID_PARAMETER);
        return;
    }

    for (index = 0; index < config->Count; index++) {
        if (config->Rules[index].SourceMakeCode == 0 ||
            config->Rules[index].SourceMakeCode > 0x00FF ||
            config->Rules[index].DestinationMakeCode == 0 ||
            config->Rules[index].DestinationMakeCode > 0x00FF ||
            (config->Rules[index].SourceFlags & ~(KEY_E0 | KEY_E1)) != 0 ||
            (config->Rules[index].DestinationFlags & ~(KEY_E0 | KEY_E1)) != 0) {
            WdfRequestComplete(Request, STATUS_INVALID_PARAMETER);
            return;
        }
    }

    WdfSpinLockAcquire(driverContext->Lock);
    driverContext->RuleCount = config->Count;
    RtlZeroMemory(driverContext->Rules, sizeof(driverContext->Rules));
    RtlCopyMemory(driverContext->Rules, config->Rules,
        config->Count * sizeof(MAGIC_KEY_MAP_RULE));
    WdfSpinLockRelease(driverContext->Lock);

    WdfRequestCompleteWithInformation(Request, STATUS_SUCCESS, 0);
}

VOID
MagicKeyboardServiceCallback(
    _In_ PDEVICE_OBJECT DeviceObject,
    _In_ PKEYBOARD_INPUT_DATA InputDataStart,
    _In_ PKEYBOARD_INPUT_DATA InputDataEnd,
    _Inout_ PULONG InputDataConsumed
)
{
    WDFDEVICE device = WdfWdmDeviceGetWdfDeviceHandle(DeviceObject);
    PDEVICE_CONTEXT deviceContext = DeviceGetContext(device);
    PDRIVER_CONTEXT driverContext = DriverGetContext(WdfDeviceGetDriver(device));
    PSERVICE_CALLBACK_ROUTINE upperService =
        (PSERVICE_CALLBACK_ROUTINE)(ULONG_PTR)deviceContext->UpperConnectData.ClassService;
    PDEVICE_OBJECT upperDevice = deviceContext->UpperConnectData.ClassDeviceObject;
    PKEYBOARD_INPUT_DATA current;
    ULONG ruleIndex;

    WdfSpinLockAcquire(driverContext->Lock);
    for (current = InputDataStart; current < InputDataEnd; current++) {
        USHORT extendedFlags = current->Flags & (KEY_E0 | KEY_E1);
        for (ruleIndex = 0; ruleIndex < driverContext->RuleCount; ruleIndex++) {
            MAGIC_KEY_MAP_RULE* rule = &driverContext->Rules[ruleIndex];
            if (current->MakeCode == rule->SourceMakeCode && extendedFlags == rule->SourceFlags) {
                current->MakeCode = rule->DestinationMakeCode;
                current->Flags = (current->Flags & ~(KEY_E0 | KEY_E1)) | rule->DestinationFlags;
                break;
            }
        }
    }
    WdfSpinLockRelease(driverContext->Lock);

    if (upperService != NULL)
        upperService(upperDevice, InputDataStart, InputDataEnd, InputDataConsumed);
}
