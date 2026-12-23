/* Runs RNNoise's own code over a file for make.py, which the README explains.

   Input: mono samples as 32-bit floating-point numbers, 1 is full scale. Output, for each frame of 480: the probability of
   a voice, the 32 gains as the network gives them, and the 480 samples. */
#include <stdio.h>
#include <string.h>
#include "rnnoise.h"
#include "rnn.h"

static float record[33];

/* denoise.c is compiled with /Dcompute_rnn=recorded_compute_rnn, so it calls this one. */
void recorded_compute_rnn(const RNNoise *model, RNNState *rnn, float *gains, float *vad, const float *input, int arch)
{
    compute_rnn(model, rnn, gains, vad, input, arch);
    record[0] = *vad;
    memcpy(record + 1, gains, 32 * sizeof(float));
}

int main(int argc, char **argv)
{
    float samples[480], result[480];
    FILE *in, *out;
    DenoiseState *state;
    int i;
    if (argc != 3 || !(in = fopen(argv[1], "rb")) || !(out = fopen(argv[2], "wb")) || !(state = rnnoise_create(NULL)))
        return 1;
    while (fread(samples, sizeof(float), 480, in) == 480) {
        for (i = 0; i < 480; i++) samples[i] *= 32768.f;
        record[0] = 0; /* A silent frame does not get to the network. */
        rnnoise_process_frame(state, result, samples);
        for (i = 0; i < 480; i++) result[i] /= 32768.f;
        fwrite(record, sizeof(float), 33, out);
        fwrite(result, sizeof(float), 480, out);
    }
    fclose(out);
    return 0;
}
