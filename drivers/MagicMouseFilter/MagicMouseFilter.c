#include <ntddk.h>
#include <wdf.h>
#include <hidclass.h>
#include <hidport.h>
#include <initguid.h>

#define MAGIC_REPORT_MAX 256
#define MAGIC_REPORT_QUEUE_CAPACITY 32
#define IOCTL_MAGIC_GET_NEXT_REPORT CTL_CODE(FILE_DEVICE_UNKNOWN, 0x800, METHOD_BUFFERED, FILE_READ_DATA)
#define IOCTL_MAGIC_GET_STATUS CTL_CODE(FILE_DEVICE_UNKNOWN, 0x801, METHOD_BUFFERED, FILE_READ_DATA)

DEFINE_GUID(GUID_DEVINTERFACE_MAGICCONTROL_HIDFILTER,
    0x8f2b47a1, 0x6b30, 0x4d2d, 0x9c, 0x6a, 0x4e, 0x2b, 0x5f, 0x3a, 0x0d, 0x71);

typedef struct _MAGIC_REPORT_PACKET {
    ULONG ReportLength;
    ULONG Sequence;
    UCHAR Report[MAGIC_REPORT_MAX];
} MAGIC_REPORT_PACKET, *PMAGIC_REPORT_PACKET;

typedef struct _MAGIC_FILTER_STATUS {
    ULONG Version;
    ULONG QueueCapacity;
    ULONG QueuedReports;
    ULONG DroppedReports;
    ULONG NextSequence;
} MAGIC_FILTER_STATUS, *PMAGIC_FILTER_STATUS;

typedef struct _DEVICE_CONTEXT {
    WDFSPINLOCK Lock;
    ULONG Head;
    ULONG Count;
    ULONG NextSequence;
    ULONG DroppedReports;
    MAGIC_REPORT_PACKET Reports[MAGIC_REPORT_QUEUE_CAPACITY];
} DEVICE_CONTEXT, *PDEVICE_CONTEXT;

WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(DEVICE_CONTEXT, DeviceGetContext);

DRIVER_INITIALIZE DriverEntry;
EVT_WDF_DRIVER_DEVICE_ADD MagicEvtDeviceAdd;
EVT_WDF_IO_QUEUE_IO_INTERNAL_DEVICE_CONTROL MagicEvtIoInternalDeviceControl;
EVT_WDF_IO_QUEUE_IO_DEVICE_CONTROL MagicEvtIoDeviceControl;
EVT_WDF_REQUEST_COMPLETION_ROUTINE MagicEvtReadReportCompletion;

static VOID
MagicStoreReport(
    _In_ WDFDEVICE Device,
    _In_reads_bytes_(Length) const UCHAR* Report,
    _In_ ULONG Length
)
{
    PDEVICE_CONTEXT context = DeviceGetContext(Device);
    ULONG tail;
    PMAGIC_REPORT_PACKET packet;

    if (Length < 2 || Length > MAGIC_REPORT_MAX)
        return;

    // Only retain the Apple touch-surface and battery report IDs.
    if (Report[0] != 0x12 && Report[0] != 0x90)
        return;

    WdfSpinLockAcquire(context->Lock);

    if (context->Count == MAGIC_REPORT_QUEUE_CAPACITY) {
        context->Head = (context->Head + 1) % MAGIC_REPORT_QUEUE_CAPACITY;
        context->Count--;
        context->DroppedReports++;
    }

    tail = (context->Head + context->Count) % MAGIC_REPORT_QUEUE_CAPACITY;
    packet = &context->Reports[tail];
    RtlZeroMemory(packet, sizeof(*packet));
    packet->ReportLength = Length;
    packet->Sequence = ++context->NextSequence;
    RtlCopyMemory(packet->Report, Report, Length);
    context->Count++;

    WdfSpinLockRelease(context->Lock);
}

VOID
MagicEvtReadReportCompletion(
    _In_ WDFREQUEST Request,
    _In_ WDFIOTARGET Target,
    _In_ PWDF_REQUEST_COMPLETION_PARAMS Params,
    _In_ WDFCONTEXT Context
)
{
    PVOID outputBuffer = NULL;
    size_t outputLength = 0;
    size_t transferred = Params->IoStatus.Information;

    UNREFERENCED_PARAMETER(Target);

    // This routine observes a forwarded request; it must always complete the
    // original request exactly once with the lower driver's original result.
    // The completion parameters are valid for IoStatus because the request
    // was formatted with WdfRequestFormatRequestUsingCurrentType.
    if (NT_SUCCESS(Params->IoStatus.Status) &&
        transferred >= 2 &&
        transferred <= MAGIC_REPORT_MAX &&
        NT_SUCCESS(WdfRequestRetrieveOutputBuffer(
            Request, 2, &outputBuffer, &outputLength)) &&
        transferred <= outputLength)
    {
        MagicStoreReport(
            (WDFDEVICE)Context,
            (const UCHAR*)outputBuffer,
            (ULONG)transferred);
    }

    WdfRequestCompleteWithInformation(
        Request,
        Params->IoStatus.Status,
        Params->IoStatus.Information);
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

    UNREFERENCED_PARAMETER(OutputBufferLength);
    UNREFERENCED_PARAMETER(InputBufferLength);

    WdfRequestFormatRequestUsingCurrentType(Request);

    if (IoControlCode == IOCTL_HID_READ_REPORT) {
        WdfRequestSetCompletionRoutine(
            Request, MagicEvtReadReportCompletion, (WDFCONTEXT)device);
    }

    if (!WdfRequestSend(Request, WdfDeviceGetIoTarget(device), WDF_NO_SEND_OPTIONS)) {
        WdfRequestComplete(Request, WdfRequestGetStatus(Request));
    }
}

VOID
MagicEvtIoDeviceControl(
    _In_ WDFQUEUE Queue,
    _In_ WDFREQUEST Request,
    _In_ size_t OutputBufferLength,
    _In_ size_t InputBufferLength,
    _In_ ULONG IoControlCode
)
{
    WDFDEVICE device = WdfIoQueueGetDevice(Queue);
    PDEVICE_CONTEXT context = DeviceGetContext(device);
    PMAGIC_REPORT_PACKET output = NULL;
    PMAGIC_REPORT_PACKET stored;
    size_t bufferLength = 0;
    NTSTATUS status;

    UNREFERENCED_PARAMETER(InputBufferLength);

    if (IoControlCode != IOCTL_MAGIC_GET_NEXT_REPORT) {
        if (IoControlCode == IOCTL_MAGIC_GET_STATUS) {
            PMAGIC_FILTER_STATUS statusOutput = NULL;
            size_t statusBufferLength = 0;

            if (OutputBufferLength < sizeof(MAGIC_FILTER_STATUS)) {
                WdfRequestComplete(Request, STATUS_BUFFER_TOO_SMALL);
                return;
            }

            status = WdfRequestRetrieveOutputBuffer(
                Request, sizeof(MAGIC_FILTER_STATUS), (PVOID*)&statusOutput, &statusBufferLength);
            if (!NT_SUCCESS(status)) {
                WdfRequestComplete(Request, status);
                return;
            }

            WdfSpinLockAcquire(context->Lock);
            statusOutput->Version = 1;
            statusOutput->QueueCapacity = MAGIC_REPORT_QUEUE_CAPACITY;
            statusOutput->QueuedReports = context->Count;
            statusOutput->DroppedReports = context->DroppedReports;
            statusOutput->NextSequence = context->NextSequence;
            WdfSpinLockRelease(context->Lock);

            WdfRequestCompleteWithInformation(
                Request, STATUS_SUCCESS, sizeof(MAGIC_FILTER_STATUS));
            return;
        }

        WdfRequestComplete(Request, STATUS_INVALID_DEVICE_REQUEST);
        return;
    }

    if (OutputBufferLength < sizeof(MAGIC_REPORT_PACKET)) {
        WdfRequestComplete(Request, STATUS_BUFFER_TOO_SMALL);
        return;
    }

    status = WdfRequestRetrieveOutputBuffer(
        Request, sizeof(MAGIC_REPORT_PACKET), (PVOID*)&output, &bufferLength);
    if (!NT_SUCCESS(status)) {
        WdfRequestComplete(Request, status);
        return;
    }

    WdfSpinLockAcquire(context->Lock);
    if (context->Count == 0) {
        WdfSpinLockRelease(context->Lock);
        WdfRequestComplete(Request, STATUS_NO_MORE_ENTRIES);
        return;
    }

    stored = &context->Reports[context->Head];
    RtlZeroMemory(output, sizeof(*output));
    output->ReportLength = stored->ReportLength;
    output->Sequence = stored->Sequence;
    RtlCopyMemory(output->Report, stored->Report, stored->ReportLength);
    context->Head = (context->Head + 1) % MAGIC_REPORT_QUEUE_CAPACITY;
    context->Count--;
    WdfSpinLockRelease(context->Lock);

    WdfRequestCompleteWithInformation(
        Request,
        STATUS_SUCCESS,
        FIELD_OFFSET(MAGIC_REPORT_PACKET, Report) + output->ReportLength);
}

NTSTATUS
MagicEvtDeviceAdd(
    _In_ WDFDRIVER Driver,
    _Inout_ PWDFDEVICE_INIT DeviceInit
)
{
    WDFDEVICE device;
    WDF_OBJECT_ATTRIBUTES deviceAttributes;
    WDF_OBJECT_ATTRIBUTES lockAttributes;
    WDF_IO_QUEUE_CONFIG queueConfig;
    PDEVICE_CONTEXT context;
    NTSTATUS status;
    UNICODE_STRING sddl;

    RtlInitUnicodeString(&sddl, L"D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GR;;;AU)");

    UNREFERENCED_PARAMETER(Driver);

    WdfFdoInitSetFilter(DeviceInit);
    WdfDeviceInitSetDeviceType(DeviceInit, FILE_DEVICE_UNKNOWN);
    WdfDeviceInitSetCharacteristics(DeviceInit, FILE_DEVICE_SECURE_OPEN, TRUE);

    status = WdfDeviceInitAssignSDDLString(DeviceInit, &sddl);
    if (!NT_SUCCESS(status))
        return status;

    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&deviceAttributes, DEVICE_CONTEXT);
    status = WdfDeviceCreate(&DeviceInit, &deviceAttributes, &device);
    if (!NT_SUCCESS(status))
        return status;

    context = DeviceGetContext(device);
    RtlZeroMemory(context, sizeof(*context));

    WDF_OBJECT_ATTRIBUTES_INIT(&lockAttributes);
    lockAttributes.ParentObject = device;
    status = WdfSpinLockCreate(&lockAttributes, &context->Lock);
    if (!NT_SUCCESS(status))
        return status;

    status = WdfDeviceCreateDeviceInterface(
        device, &GUID_DEVINTERFACE_MAGICCONTROL_HIDFILTER, NULL);
    if (!NT_SUCCESS(status))
        return status;

    WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(
        &queueConfig, WdfIoQueueDispatchParallel);
    queueConfig.EvtIoInternalDeviceControl = MagicEvtIoInternalDeviceControl;
    queueConfig.EvtIoDeviceControl = MagicEvtIoDeviceControl;

    return WdfIoQueueCreate(
        device, &queueConfig, WDF_NO_OBJECT_ATTRIBUTES, WDF_NO_HANDLE);
}

NTSTATUS
DriverEntry(
    _In_ PDRIVER_OBJECT DriverObject,
    _In_ PUNICODE_STRING RegistryPath
)
{
    WDF_DRIVER_CONFIG config;

    WDF_DRIVER_CONFIG_INIT(&config, MagicEvtDeviceAdd);
    return WdfDriverCreate(
        DriverObject, RegistryPath, WDF_NO_OBJECT_ATTRIBUTES,
        &config, WDF_NO_HANDLE);
}
