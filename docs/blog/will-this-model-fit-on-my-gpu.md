---
date: 2026-12-18
updated: 2026-12-24
seo_title: "Will This Model Fit on My GPU? The Math for Local LLMs"
description: "How to tell whether a local LLM fits in 8, 12 or 16 GB of VRAM, why context can cost more memory than the model, and how to check in Ollama."
---

# Will this model fit on my GPU? The math for local LLMs

*18 December 2026 · Updated 24 December 2026 · AI coding*

You have a 12 GB card. The model is a 4.9 GB download. It should fit with room to spare, and then you
raise the context window for coding and everything slows to a crawl.

The download size is only half the calculation. Here is the other half.

## Two things live in video memory

1. **The weights.** The model itself. Roughly the size of the file you downloaded, and it does not
   change while you use it.
2. **The KV cache.** For every token in the context window, the model keeps some numbers for each
   layer so it does not recompute them. This grows **linearly with the context length**.

Then add some overhead for the runtime, and whatever Windows and your browser are already using.

## Calculating the second one

For a standard transformer, the cache per token is:

```text
2 (keys and values) × layers × KV heads × head size × bytes per number
```

Take Llama 3.1 8B. It has 32 layers, 8 KV heads and a head size of 128 (a model dimension of 4,096
split over 32 attention heads). At the default 16-bit precision, 2 bytes per number:

```text
2 × 32 × 8 × 128 × 2 = 131,072 bytes = 128 KiB per token
```

128 KiB sounds like nothing. Multiply it:

| Context window | KV cache | With the 4.9 GB (4.6 GiB) model |
| ---: | ---: | ---: |
| 4,096 | 0.5 GiB | about 5.1 GiB |
| 16,384 | 2 GiB | about 6.6 GiB |
| 32,768 | 4 GiB | about 8.6 GiB |
| 65,536 | 8 GiB | about 12.6 GiB |

![Stacked bars for Llama 3.1 8B at 4k, 16k, 32k and 64k context. The weights stay at 4.6 GiB while the KV cache grows from 0.5 to 8 GiB, crossing the 12 GiB line at 64k](images/vram-by-context.svg)

At 64k, the cache is **bigger than the model**. That is why the 12 GB card that ran it happily in a
chat window falls over as a coding agent. And coding agents do want the room: Ollama's own docs
suggest at least 64,000 tokens for agents and coding tools.

## Three ways to make it fit

- **Quantize the cache.** Ollama can store it in 8 bits instead of 16 with
  `OLLAMA_KV_CACHE_TYPE=q8_0`, which its docs put at about half the memory with very little quality
  loss. `q4_0` is about a quarter, with a more noticeable loss. It uses Flash Attention, and it
  applies to every model the server loads.
- **Use a shorter window.** 32k is tight for an agent but workable for small tasks.
- **Use a smaller model or a smaller quantization of it.** This shrinks the weights. Check that it
  still calls tools reliably; a model that fits and cannot use tools is no use as an agent.

![The same model at 64k context drawn against 8, 12 and 16 GB cards, with a 16-bit cache and an 8-bit cache. The 8-bit version fits on 12 GB](images/vram-fit.svg)

### What that means for 8, 12 and 16 GB cards

Stay with Llama 3.1 8B at 64k for a moment. The weights take 4.6 GiB. A 16-bit KV cache adds 8 GiB,
and halving the cache to 8 bits brings it to about 4 GiB. These totals are before runtime overhead
and whatever else is using the GPU:

| Card memory | 16-bit KV cache at 64k | 8-bit KV cache at 64k | What the arithmetic suggests |
| ---: | ---: | ---: | --- |
| 8 GB | about 12.6 GiB | about 8.6 GiB | Too big at 64k. Try a shorter window, a smaller model or a smaller quantization. |
| 12 GB | about 12.6 GiB | about 8.6 GiB | Tight at 16 bits before overhead; the 8-bit cache leaves room for the rest. |
| 16 GB | about 12.6 GiB | about 8.6 GiB | The 16-bit cache may fit if the rest of the desktop leaves enough free; 8-bit is the safer choice. |

Those are estimates for one model, not a buying guide for every GPU. Larger models have more weights
and often a larger cache per token; smaller models or more aggressive weight quantization reduce the
first number. The only trustworthy answer for your machine is still `ollama ps` after loading the
model and sending it a request.

## Don't trust the math, check

The formula gets you to the right card. It does not know about your driver, your second monitor or
the model's particular architecture (some newer ones use attention variants that need much less
cache). So load the model, send it something and run:

```powershell
ollama ps
```

Look at the `PROCESSOR` column:

- `100% GPU` means it fits.
- Something like `48%/52% CPU/GPU` means it does not. Part of the model is running from system
  memory, and generation will be much slower.

## The short version

1. Find the model's file size.
2. Add the KV cache for the context **you will actually use**, not the default.
3. Leave a gigabyte or two free.
4. Confirm with `ollama ps`.

Once it fits, [here is how to use it as a coding agent on Windows](local-models-ollama-lm-studio.md).

## Sources

- Meta, [The Llama 3 Herd of Models](https://arxiv.org/abs/2407.21783), Table 3, for layers, dimension and heads
- Ollama, [Llama 3.1 model page](https://ollama.com/library/llama3.1), for the download size
- Ollama, [Context length](https://docs.ollama.com/context-length)
- Ollama, [FAQ](https://docs.ollama.com/faq), for KV cache types and `ollama ps`
