// A small MP3 encoder: 44.1 kHz, one or two channels (interleaved, -1 to 1). The file is the caller's.
#pragma once
#include <stdio.h>
typedef struct Mp3 Mp3;
Mp3 *mp3_open(FILE *f, int channels, int kbit);
int mp3_write(Mp3 *m, const float *s, int frames); // 0: the disk is full
int mp3_close(Mp3 *m);
