// Windows Explorer thumbnail handler for ImageSkeletonizer project files (.isk).
//
// A .isk file is a zip archive. ImageSkeletonizer stores a small "thumbnail.png" in it, uncompressed, so this
// handler only has to find that entry via the zip central directory and decode the PNG with WIC. No zip library,
// no inflate. The DLL is registered per-user (HKCU) by the app itself; see FileAssociations.cs.
//
// Build (MinGW-w64):  see build.sh
// MIT licence, (c) timmehtimmeh.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <objbase.h>
#include <shlwapi.h>
#include <thumbcache.h>
#include <wincodec.h>
#include <new>
#include <string.h>
#include "IskZip.h"

// {7FE9A0C3-3E02-4C0A-A954-6203FD056742}
static const CLSID CLSID_IskThumbnail = {0x7fe9a0c3, 0x3e02, 0x4c0a, {0xa9, 0x54, 0x62, 0x03, 0xfd, 0x05, 0x67, 0x42}};

// Not in every MinGW import library, so defined here (values from thumbcache.h / shobjidl.h).
static const IID IID_IThumbnailProvider_ = {0xe357fccd, 0xa995, 0x4576, {0xb0, 0x1f, 0x23, 0x46, 0x30, 0x15, 0x4e, 0x96}};
static const IID IID_IInitializeWithStream_ = {0xb824b49d, 0x22ac, 0x4161, {0xac, 0x8a, 0x99, 0x16, 0xe8, 0xfa, 0x3f, 0x7f}};

static long g_refModule = 0;

// ---------------------------------------------------------------------------------------------------------------
// Minimal zip reading (platform-neutral part lives in IskZip.h so it can be unit-tested natively)
// ---------------------------------------------------------------------------------------------------------------

static int StreamRead(void *ctx, unsigned long long pos, void *buf, unsigned long len)
{
    IStream *s = (IStream *)ctx;
    LARGE_INTEGER li;
    li.QuadPart = (LONGLONG)pos;
    if (FAILED(s->Seek(li, STREAM_SEEK_SET, nullptr))) return 0;
    BYTE *b = (BYTE *)buf;
    while (len > 0)
    {
        ULONG got = 0;
        if (FAILED(s->Read(b, len, &got)) || got == 0) return 0;
        b += got;
        len -= got;
    }
    return 1;
}
static void *TaskAlloc(unsigned long n) { return CoTaskMemAlloc(n); }
static void TaskFree(void *p) { CoTaskMemFree(p); }

// Returns a newly allocated (CoTaskMemAlloc) copy of thumbnail.png.
static HRESULT ExtractThumbnail(IStream *s, BYTE **outData, ULONG *outLen)
{
    STATSTG st = {};
    HRESULT hr = s->Stat(&st, STATFLAG_NONAME);
    if (FAILED(hr)) return hr;
    unsigned long len = 0;
    unsigned char *data = nullptr;
    if (!isk_find_stored_entry(StreamRead, s, st.cbSize.QuadPart, "thumbnail.png", TaskAlloc, TaskFree, &data, &len))
        return E_FAIL;
    *outData = data;
    *outLen = (ULONG)len;
    return S_OK;
}

// ---------------------------------------------------------------------------------------------------------------
// PNG -> HBITMAP via WIC
// ---------------------------------------------------------------------------------------------------------------

static HRESULT DecodeToBitmap(const BYTE *png, ULONG len, UINT cx, HBITMAP *phbmp)
{
    *phbmp = nullptr;
    IWICImagingFactory *factory = nullptr;
    HRESULT hr = CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&factory));
    if (FAILED(hr)) return hr;

    IStream *mem = SHCreateMemStream(png, len);
    IWICBitmapDecoder *decoder = nullptr;
    IWICBitmapFrameDecode *frame = nullptr;
    IWICBitmapScaler *scaler = nullptr;
    IWICFormatConverter *conv = nullptr;
    if (!mem) hr = E_OUTOFMEMORY;
    if (SUCCEEDED(hr)) hr = factory->CreateDecoderFromStream(mem, nullptr, WICDecodeMetadataCacheOnDemand, &decoder);
    if (SUCCEEDED(hr)) hr = decoder->GetFrame(0, &frame);

    UINT w = 0, h = 0;
    if (SUCCEEDED(hr)) hr = frame->GetSize(&w, &h);
    if (SUCCEEDED(hr) && (w == 0 || h == 0)) hr = E_FAIL;

    IWICBitmapSource *src = frame;
    UINT tw = w, th = h;
    if (SUCCEEDED(hr) && cx > 0 && (w > cx || h > cx))
    {
        double scale = (double)cx / (w > h ? w : h);
        tw = (UINT)(w * scale + 0.5); if (tw < 1) tw = 1;
        th = (UINT)(h * scale + 0.5); if (th < 1) th = 1;
        hr = factory->CreateBitmapScaler(&scaler);
        if (SUCCEEDED(hr)) hr = scaler->Initialize(frame, tw, th, WICBitmapInterpolationModeFant);
        if (SUCCEEDED(hr)) src = scaler;
    }
    if (SUCCEEDED(hr)) hr = factory->CreateFormatConverter(&conv);
    if (SUCCEEDED(hr))
        hr = conv->Initialize(src, GUID_WICPixelFormat32bppPBGRA, WICBitmapDitherTypeNone, nullptr, 0.0, WICBitmapPaletteTypeCustom);

    if (SUCCEEDED(hr))
    {
        BITMAPINFO bmi = {};
        bmi.bmiHeader.biSize = sizeof(bmi.bmiHeader);
        bmi.bmiHeader.biWidth = (LONG)tw;
        bmi.bmiHeader.biHeight = -(LONG)th; // top-down
        bmi.bmiHeader.biPlanes = 1;
        bmi.bmiHeader.biBitCount = 32;
        bmi.bmiHeader.biCompression = BI_RGB;
        void *bits = nullptr;
        HBITMAP hbmp = CreateDIBSection(nullptr, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
        if (!hbmp) hr = E_OUTOFMEMORY;
        else
        {
            hr = conv->CopyPixels(nullptr, tw * 4, tw * 4 * th, (BYTE *)bits);
            if (SUCCEEDED(hr)) *phbmp = hbmp;
            else DeleteObject(hbmp);
        }
    }

    if (conv) conv->Release();
    if (scaler) scaler->Release();
    if (frame) frame->Release();
    if (decoder) decoder->Release();
    if (mem) mem->Release();
    factory->Release();
    return hr;
}

// ---------------------------------------------------------------------------------------------------------------
// COM objects
// ---------------------------------------------------------------------------------------------------------------

class IskThumbnailProvider final : public IInitializeWithStream, public IThumbnailProvider
{
    long _ref = 1;
    IStream *_stream = nullptr;

public:
    IskThumbnailProvider() { InterlockedIncrement(&g_refModule); }
    ~IskThumbnailProvider()
    {
        if (_stream) _stream->Release();
        InterlockedDecrement(&g_refModule);
    }

    IFACEMETHODIMP QueryInterface(REFIID riid, void **ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IInitializeWithStream_)
            *ppv = static_cast<IInitializeWithStream *>(this);
        else if (riid == IID_IThumbnailProvider_)
            *ppv = static_cast<IThumbnailProvider *>(this);
        else
        {
            *ppv = nullptr;
            return E_NOINTERFACE;
        }
        AddRef();
        return S_OK;
    }
    IFACEMETHODIMP_(ULONG) AddRef() override { return (ULONG)InterlockedIncrement(&_ref); }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        long r = InterlockedDecrement(&_ref);
        if (r == 0) delete this;
        return (ULONG)r;
    }

    IFACEMETHODIMP Initialize(IStream *stream, DWORD) override
    {
        if (_stream) return HRESULT_FROM_WIN32(ERROR_ALREADY_INITIALIZED);
        if (!stream) return E_INVALIDARG;
        _stream = stream;
        _stream->AddRef();
        return S_OK;
    }

    IFACEMETHODIMP GetThumbnail(UINT cx, HBITMAP *phbmp, WTS_ALPHATYPE *pdwAlpha) override
    {
        if (!phbmp || !pdwAlpha) return E_POINTER;
        *phbmp = nullptr;
        *pdwAlpha = WTSAT_ARGB;
        if (!_stream) return E_UNEXPECTED;
        BYTE *png = nullptr;
        ULONG len = 0;
        HRESULT hr = ExtractThumbnail(_stream, &png, &len);
        if (FAILED(hr)) return hr;
        hr = DecodeToBitmap(png, len, cx, phbmp);
        CoTaskMemFree(png);
        return hr;
    }
};

class ClassFactory final : public IClassFactory
{
    long _ref = 1;

public:
    IFACEMETHODIMP QueryInterface(REFIID riid, void **ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IClassFactory)
        {
            *ppv = static_cast<IClassFactory *>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    IFACEMETHODIMP_(ULONG) AddRef() override { return (ULONG)InterlockedIncrement(&_ref); }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        long r = InterlockedDecrement(&_ref);
        if (r == 0) delete this;
        return (ULONG)r;
    }
    IFACEMETHODIMP CreateInstance(IUnknown *outer, REFIID riid, void **ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        auto *p = new (std::nothrow) IskThumbnailProvider();
        if (!p) return E_OUTOFMEMORY;
        HRESULT hr = p->QueryInterface(riid, ppv);
        p->Release();
        return hr;
    }
    IFACEMETHODIMP LockServer(BOOL lock) override
    {
        if (lock) InterlockedIncrement(&g_refModule);
        else InterlockedDecrement(&g_refModule);
        return S_OK;
    }
};

extern "C" HRESULT __stdcall DllGetClassObject(REFCLSID clsid, REFIID riid, void **ppv)
{
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    if (clsid != CLSID_IskThumbnail) return CLASS_E_CLASSNOTAVAILABLE;
    auto *f = new (std::nothrow) ClassFactory();
    if (!f) return E_OUTOFMEMORY;
    HRESULT hr = f->QueryInterface(riid, ppv);
    f->Release();
    return hr;
}

extern "C" HRESULT __stdcall DllCanUnloadNow() { return g_refModule == 0 ? S_OK : S_FALSE; }

BOOL WINAPI DllMain(HINSTANCE inst, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) DisableThreadLibraryCalls(inst);
    return TRUE;
}
