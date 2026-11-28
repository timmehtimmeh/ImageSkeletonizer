// Native test of IskZip.h:  g++ -o /tmp/test_zip test_zip.cpp && /tmp/test_zip file.isk out.png
#include <stdio.h>
#include <stdlib.h>
#include "IskZip.h"
static int rd(void *ctx, unsigned long long pos, void *buf, unsigned long len)
{
    FILE *f = (FILE *)ctx;
    return fseeko(f, (off_t)pos, SEEK_SET) == 0 && fread(buf, 1, len, f) == len;
}
static void *al(unsigned long n) { return malloc(n); }
int main(int argc, char **argv)
{
    FILE *f = fopen(argv[1], "rb");
    if (!f) return 3;
    fseeko(f, 0, SEEK_END);
    unsigned long long size = (unsigned long long)ftello(f);
    unsigned char *d; unsigned long n;
    if (!isk_find_stored_entry(rd, f, size, "thumbnail.png", al, free, &d, &n)) { puts("not found"); return 1; }
    FILE *o = fopen(argv[2], "wb"); fwrite(d, 1, n, o); fclose(o);
    printf("found %lu bytes\n", n);
    return 0;
}
