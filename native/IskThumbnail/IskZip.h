// Finds a *stored* (uncompressed) entry in a zip archive through a random-access read callback.
// Platform-neutral so it can be tested natively (see test_zip.cpp). MIT licence, (c) timmehtimmeh.
#pragma once
#include <string.h>

typedef int (*isk_read_fn)(void *ctx, unsigned long long pos, void *buf, unsigned long len); // 1 = ok
typedef void *(*isk_alloc_fn)(unsigned long n);
typedef void (*isk_free_fn)(void *p);

static inline unsigned isk_rd16(const unsigned char *p) { return (unsigned)(p[0] | (p[1] << 8)); }
static inline unsigned long isk_rd32(const unsigned char *p)
{
    return (unsigned long)p[0] | ((unsigned long)p[1] << 8) | ((unsigned long)p[2] << 16) | ((unsigned long)p[3] << 24);
}

// Returns 1 and an allocated copy of the entry's bytes, or 0 if absent, compressed, oversized or malformed.
static int isk_find_stored_entry(isk_read_fn read, void *ctx, unsigned long long size, const char *name,
                                 isk_alloc_fn alloc, isk_free_fn freefn, unsigned char **out, unsigned long *outLen)
{
    const unsigned long kMaxEntry = 16ul * 1024ul * 1024ul, kMaxCd = 64ul * 1024ul * 1024ul;
    *out = 0;
    *outLen = 0;
    if (size < 22) return 0;

    // End-of-central-directory record: within the last 22 + 65535 (max comment) bytes.
    unsigned long tail = (unsigned long)(size < 22 + 65535 ? size : 22 + 65535);
    unsigned char *buf = (unsigned char *)alloc(tail);
    if (!buf) return 0;
    if (!read(ctx, size - tail, buf, tail)) { freefn(buf); return 0; }
    long eocd = -1;
    for (long i = (long)tail - 22; i >= 0; i--)
        if (isk_rd32(buf + i) == 0x06054b50ul) { eocd = i; break; }
    if (eocd < 0) { freefn(buf); return 0; }
    unsigned long cdSize = isk_rd32(buf + eocd + 12), cdOffset = isk_rd32(buf + eocd + 16);
    freefn(buf);
    if (cdSize == 0 || cdSize > kMaxCd || (unsigned long long)cdOffset + cdSize > size) return 0;

    unsigned char *cd = (unsigned char *)alloc(cdSize);
    if (!cd) return 0;
    if (!read(ctx, cdOffset, cd, cdSize)) { freefn(cd); return 0; }

    int ok = 0;
    unsigned long p = 0, want = (unsigned long)strlen(name);
    while (p + 46 <= cdSize && isk_rd32(cd + p) == 0x02014b50ul)
    {
        unsigned method = isk_rd16(cd + p + 10);
        unsigned long comp = isk_rd32(cd + p + 20), uncomp = isk_rd32(cd + p + 24);
        unsigned nameLen = isk_rd16(cd + p + 28), extraLen = isk_rd16(cd + p + 30), commentLen = isk_rd16(cd + p + 32);
        unsigned long local = isk_rd32(cd + p + 42);
        if (p + 46 + nameLen > cdSize) break;
        if (nameLen == want && memcmp(cd + p + 46, name, nameLen) == 0)
        {
            unsigned char lh[30];
            if (method != 0 || comp != uncomp || comp == 0 || comp > kMaxEntry) break;
            if (!read(ctx, local, lh, sizeof lh) || isk_rd32(lh) != 0x04034b50ul) break;
            unsigned long long dataPos = (unsigned long long)local + 30 + isk_rd16(lh + 26) + isk_rd16(lh + 28);
            if (dataPos + comp > size) break;
            unsigned char *data = (unsigned char *)alloc(comp);
            if (!data) break;
            if (!read(ctx, dataPos, data, comp)) { freefn(data); break; }
            *out = data;
            *outLen = comp;
            ok = 1;
            break;
        }
        p += 46 + nameLen + extraLen + commentLen;
    }
    freefn(cd);
    return ok;
}
