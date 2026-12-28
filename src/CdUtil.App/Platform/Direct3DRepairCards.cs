using System.Runtime.InteropServices;
using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>
/// The graphics card through Direct3D 11 compute shaders, which come with Windows: the hardware
/// adapter with the most memory of its own, never Windows' software renderer.
/// </summary>
// @spec REPAIR-050
public sealed unsafe class Direct3DRepairCards : IRepairCards
{
    /// <summary>One adapter Windows lists, by its place in the list.</summary>
    public sealed record Adapter(int Index, string Name, uint Vendor, long Memory);

    private const uint SoftwareVendor = 0x1414;

    /// <summary>The adapter to use: a hardware one with the most memory of its own.</summary>
    public static Adapter? Choose(IReadOnlyList<Adapter> adapters) =>
        adapters.Where(a => a.Vendor != SoftwareVendor).OrderByDescending(a => a.Memory).ThenBy(a => a.Index).FirstOrDefault();

    public IRepairCard? Open()
    {
        void* factory = null;
        var listed = new List<(Adapter Adapter, nint Pointer)>();
        try
        {
            var id = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
            if (CreateDXGIFactory1(&id, &factory) < 0) return null;
            for (uint i = 0; ; i++)
            {
                void* adapter;
                if (((delegate* unmanaged[Stdcall]<void*, uint, void**, int>)Method(factory, 7))(factory, i, &adapter) < 0) break;
                var desc = stackalloc byte[304];
                if (((delegate* unmanaged[Stdcall]<void*, byte*, int>)Method(adapter, 8))(adapter, desc) < 0)
                {
                    Release(adapter);
                    continue;
                }

                var name = new string((char*)desc);
                listed.Add((new Adapter((int)i, name, *(uint*)(desc + 256), (long)*(nuint*)(desc + 272)), (nint)adapter));
            }

            if (Choose(listed.Select(l => l.Adapter).ToList()) is not { } chosen) return null;
            return new Card((void*)listed.First(l => l.Adapter == chosen).Pointer, chosen.Name);
        }
        finally
        {
            foreach (var (_, pointer) in listed) Release((void*)pointer);
            Release(factory);
        }
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(Guid* id, void** factory);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(
        void* adapter, int driverType, nint software, uint flags, int* levels, uint count, uint sdk, void** device, int* level, void** context);

    [DllImport("d3dcompiler_47.dll")]
    private static extern int D3DCompile(
        byte* source, nuint length, byte* name, void* defines, void* include, byte* entry, byte* target, uint flags1, uint flags2,
        void** code, void** errors);

    // @spec REPAIR-057
    /// <summary>Puts the device's work behind other programs' on the card; a card that will not is used as it is.</summary>
    private static void BehindOthers(void* device)
    {
        var id = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        void* shared;
        if (((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)Method(device, 0))(device, &id, &shared) < 0) return;
        // IDXGIDevice.SetGPUThreadPriority, from -7 (lowest) to 7.
        ((delegate* unmanaged[Stdcall]<void*, int, int>)Method(shared, 10))(shared, -7);
        Release(shared);
    }

    private static void* Method(void* o, int index) => (*(void***)o)[index];

    private static void Release(void* o)
    {
        if (o != null) ((delegate* unmanaged[Stdcall]<void*, uint>)Method(o, 2))(o);
    }

    private static void Ok(int result, string what)
    {
        if (result < 0) throw new InvalidOperationException($"{what} failed: 0x{result:X8}");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BufferDesc
    {
        public uint Bytes, Usage, Bind, Cpu, Misc, Stride;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped
    {
        public void* Data;
        public uint Row, Depth;
    }

    /// <summary>
    /// GF(2^16) with polynomial 0x1100B, two 16-bit words to a uint. D multiplies both by 2, H by
    /// 2^-1. Syn carries every column's 16 syndromes on through Rows rows; Roots evaluates two
    /// locators a thread at 2^-r for each r below Rows and keeps the first 8 zeros of each. Guess
    /// tries, a thread to each guess of the second and third words of one of Rows sets, every guess
    /// of the first, as GuessSets lays them out.
    /// </summary>
    private const string Shaders = """
        cbuffer C : register(b0) { uint Rows; uint3 Unused; }
        StructuredBuffer<uint> In : register(t0);
        RWStructuredBuffer<uint> Out : register(u0);
        uint D(uint v) { return ((v & 0x7FFF7FFF) << 1) ^ (((v >> 15) & 0x00010001) * 0x100B); }
        uint H(uint v) { return ((v >> 1) & 0x7FFF7FFF) ^ ((v & 0x00010001) * 0x8805); }
        [numthreads(64, 1, 1)] void Syn(uint3 id : SV_DispatchThreadID)
        {
            uint p = id.x; if (p >= 5880) return; uint s[16]; uint x;
            [unroll] for (x = 0; x < 16; x++) s[x] = Out[x * 5880 + p];
            [loop] for (uint r = 0; r < Rows; r++)
            {
                uint w = In[r * 5880 + p];
                [unroll] for (uint y = 0; y < 16; y++) { [unroll] for (uint k = 0; k < y; k++) s[y] = D(s[y]); s[y] ^= w; }
            }
            [unroll] for (x = 0; x < 16; x++) Out[x * 5880 + p] = s[x];
        }
        [numthreads(64, 1, 1)] void Roots(uint3 id : SV_DispatchThreadID)
        {
            uint p = id.x; if (p >= 5880) return; uint t[8]; uint j;
            [unroll] for (j = 0; j < 8; j++) t[j] = In[p * 8 + j];
            uint a = 0, b = 0;
            [loop] for (uint r = 0; r < Rows; r++)
            {
                uint v = 0x00010001;
                [unroll] for (uint i = 0; i < 8; i++) { v ^= t[i]; [unroll] for (uint k = 0; k <= i; k++) t[i] = H(t[i]); }
                if ((v & 0xFFFF) == 0 && a < 8) { Out[p * 20 + 2 + a] = r; a++; }
                if ((v >> 16) == 0 && b < 8) { Out[p * 20 + 10 + b] = r; b++; }
            }
            Out[p * 20] = a; Out[p * 20 + 1] = b;
        }
        uint M(uint a, uint b)
        {
            uint r = 0;
            [loop] for (uint k = 0; k < 16; k++) { if (b & 1) r ^= a; b >>= 1; a <<= 1; if (a & 0x10000) a ^= 0x1100B; }
            return r;
        }
        int Signed(uint v) { return ((int)(v << 16)) >> 16; }
        [numthreads(64, 1, 1)] void Guess(uint3 id : SV_DispatchThreadID)
        {
            uint set = id.x / 5625; if (set >= Rows) return;
            uint cell = id.x % 5625; uint s = set * 120; uint o = set * 16875 + 3 * cell;
            int db = (int)(cell / 75) - 37, dc = (int)(cell % 75) - 37;
            uint eb = (In[s + 115] ^ (uint)((int)In[s + 116] + db)) & 0xFFFF;
            uint ec = (In[s + 117] ^ (uint)((int)In[s + 118] + dc)) & 0xFFFF;
            if (eb == 0 || ec == 0) { Out[o] = 0; Out[o + 1] = 0xFFFFFFFF; Out[o + 2] = 0; return; }
            uint n = In[s]; uint d[16]; uint i;
            [loop] for (i = 0; i < n; i++) d[i] = In[s + 1 + 7 * i] ^ M(In[s + 3 + 7 * i], eb) ^ M(In[s + 4 + 7 * i], ec);
            uint fits = 0, best = 0xFFFFFFFF, at = 0;
            [loop] for (int da = -37; da <= 37; da++)
            {
                uint ea = (In[s + 113] ^ (uint)((int)In[s + 114] + da)) & 0xFFFF;
                if (ea == 0) continue;
                uint sum = (uint)(abs(da) + abs(db) + abs(dc)); bool ok = true;
                [loop] for (i = 0; i < n && ok; i++)
                {
                    uint x = d[i] ^ M(In[s + 2 + 7 * i], ea);
                    int off = abs(Signed(In[s + 5 + 7 * i] ^ x) - (int)In[s + 6 + 7 * i]);
                    if (x == 0 || off > (int)In[s + 7 + 7 * i]) ok = false; else sum += (uint)off;
                }
                if (!ok) continue;
                fits++;
                if (sum < best) { best = sum; at = (uint)(da + 37) * 5625 + cell; }
            }
            Out[o] = fits; Out[o + 1] = best; Out[o + 2] = at;
        }
        """;

    private sealed class Card : IRepairCard
    {
        private const int Stride = 11760;
        private const int Pairs = Stride / 2;
        private const uint RowBytes = Stride * 2;
        private const int RowsAtOnce = 400;
        private const int Groups = (Pairs + 63) / 64;
        private const uint StateBytes = 16 * RowBytes;
        private const uint RootBytes = Pairs * 20 * 4;
        private const int SetsAtOnce = 32;
        private const uint GuessBytes = SetsAtOnce * GuessSets.ResultSize * 4;

        private void* _device;
        private void* _context;
        private void* _syn;
        private void* _roots;
        private void* _input;
        private void* _inputView;
        private void* _state;
        private void* _stateView;
        private void* _found;
        private void* _foundView;
        private void* _back;
        private void* _constants;
        private void* _guess;
        private void* _guessed;
        private void* _guessedView;

        public Card(void* adapter, string name)
        {
            Name = name;
            try
            {
                void* device;
                void* context;
                var level = 0xb000;
                int got;
                Ok(D3D11CreateDevice(adapter, 0, 0, 0, &level, 1, 7, &device, &got, &context), "D3D11CreateDevice");
                _device = device;
                _context = context;
                BehindOthers(device);
                _syn = Shader("Syn");
                _roots = Shader("Roots");
                _guess = Shader("Guess");
                _guessed = Buffer(GuessBytes, 0, 0x80, 0, 0x40, 4);
                _guessedView = View(_guessed, 8);
                _input = Buffer(RowsAtOnce * RowBytes, 2, 8, 0x10000, 0x40, 4);
                _inputView = View(_input, 7);
                _state = Buffer(StateBytes, 0, 0x80, 0, 0x40, 4);
                _stateView = View(_state, 8);
                _found = Buffer(RootBytes, 0, 0x80, 0, 0x40, 4);
                _foundView = View(_found, 8);
                _back = Buffer(Math.Max(Math.Max(StateBytes, RootBytes), GuessBytes), 3, 0, 0x20000, 0, 0);
                _constants = Buffer(16, 2, 4, 0x10000, 0, 0);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public string Name { get; }

        private void* Shader(string entry)
        {
            var source = Encoding.ASCII.GetBytes(Shaders);
            void* code = null;
            void* errors = null;
            fixed (byte* s = source)
            fixed (byte* e = Encoding.ASCII.GetBytes(entry + "\0"))
            fixed (byte* t = "cs_5_0\0"u8)
            {
                if (D3DCompile(s, (nuint)source.Length, null, null, null, e, t, 1u << 15, 0, &code, &errors) < 0)
                {
                    var why = errors == null ? "unknown" : Marshal.PtrToStringAnsi((nint)((delegate* unmanaged[Stdcall]<void*, void*>)Method(errors, 3))(errors));
                    Release(errors);
                    throw new InvalidOperationException("shader: " + why);
                }
            }

            try
            {
                var bytes = ((delegate* unmanaged[Stdcall]<void*, void*>)Method(code, 3))(code);
                var length = ((delegate* unmanaged[Stdcall]<void*, nuint>)Method(code, 4))(code);
                void* shader;
                Ok(((delegate* unmanaged[Stdcall]<void*, void*, nuint, void*, void**, int>)Method(_device, 18))(_device, bytes, length, null, &shader), "CreateComputeShader");
                return shader;
            }
            finally
            {
                Release(code);
                Release(errors);
            }
        }

        private void* Buffer(uint bytes, uint usage, uint bind, uint cpu, uint misc, uint stride)
        {
            var desc = new BufferDesc { Bytes = bytes, Usage = usage, Bind = bind, Cpu = cpu, Misc = misc, Stride = stride };
            void* buffer;
            Ok(((delegate* unmanaged[Stdcall]<void*, BufferDesc*, void*, void**, int>)Method(_device, 3))(_device, &desc, null, &buffer), "CreateBuffer");
            return buffer;
        }

        private void* View(void* buffer, int method)
        {
            void* view;
            Ok(((delegate* unmanaged[Stdcall]<void*, void*, void*, void**, int>)Method(_device, method))(_device, buffer, null, &view), "CreateView");
            return view;
        }

        private Mapped Map(void* resource, int how)
        {
            Mapped mapped;
            Ok(((delegate* unmanaged[Stdcall]<void*, void*, uint, int, uint, Mapped*, int>)Method(_context, 14))(_context, resource, 0, how, 0, &mapped), "Map");
            return mapped;
        }

        private void Unmap(void* resource) => ((delegate* unmanaged[Stdcall]<void*, void*, uint, void>)Method(_context, 15))(_context, resource, 0);

        private void Run(void* shader, void* output, uint rows, uint groups = Groups)
        {
            var constants = Map(_constants, 4);
            *(uint*)constants.Data = rows;
            Unmap(_constants);
            var input = _inputView;
            var buffer = _constants;
            ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Method(_context, 67))(_context, 0, 1, &input);
            ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, uint*, void>)Method(_context, 68))(_context, 0, 1, &output, null);
            ((delegate* unmanaged[Stdcall]<void*, void*, void*, uint, void>)Method(_context, 69))(_context, shader, null, 0);
            ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Method(_context, 71))(_context, 0, 1, &buffer);
            ((delegate* unmanaged[Stdcall]<void*, uint, uint, uint, void>)Method(_context, 41))(_context, groups, 1, 1);
        }

        private void Back(void* from, uint bytes, Span<byte> into)
        {
            var box = stackalloc uint[6] { 0, 0, 0, bytes, 1, 1 };
            ((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint, uint, void*, uint, uint*, void>)Method(_context, 46))(_context, _back, 0, 0, 0, 0, from, 0, box);
            var mapped = Map(_back, 1);
            try
            {
                new Span<byte>(mapped.Data, (int)bytes).CopyTo(into);
            }
            finally
            {
                Unmap(_back);
            }
        }

        public void Syndromes(ReadOnlySpan<ushort> rows, int levels, Span<ushort> into)
        {
            var zero = stackalloc uint[4];
            ((delegate* unmanaged[Stdcall]<void*, void*, uint*, void>)Method(_context, 51))(_context, _stateView, zero);
            var count = rows.Length / Stride;
            for (var at = 0; at < count; at += RowsAtOnce)
            {
                var n = Math.Min(RowsAtOnce, count - at);
                var mapped = Map(_input, 4);
                try
                {
                    MemoryMarshal.AsBytes(rows.Slice(at * Stride, n * Stride)).CopyTo(new Span<byte>(mapped.Data, (int)(n * RowBytes)));
                }
                finally
                {
                    Unmap(_input);
                }

                Run(_syn, _stateView, (uint)n);
            }

            var all = new ushort[16 * Stride];
            Back(_state, StateBytes, MemoryMarshal.AsBytes(all.AsSpan()));
            all.AsSpan(0, levels * Stride).CopyTo(into);
        }

        public int[]?[] Roots(IReadOnlyList<ushort[]> locators, int rows)
        {
            var found = new int[]?[locators.Count];
            var results = new uint[Pairs * 20];
            for (var at = 0; at < locators.Count; at += Stride)
            {
                var n = Math.Min(Stride, locators.Count - at);
                var mapped = Map(_input, 4);
                try
                {
                    var into = (uint*)mapped.Data;
                    for (var p = 0; p < Pairs; p++)
                        for (var j = 0; j < 8; j++)
                            into[p * 8 + j] = Coefficient(2 * p, j) | (uint)Coefficient(2 * p + 1, j) << 16;
                }
                finally
                {
                    Unmap(_input);
                }

                ushort Coefficient(int i, int j) => i < n && j + 1 < locators[at + i].Length ? locators[at + i][j + 1] : (ushort)0;

                Run(_roots, _foundView, (uint)rows);
                Back(_found, RootBytes, MemoryMarshal.AsBytes(results.AsSpan()));
                for (var i = 0; i < n; i++)
                {
                    int pair = i / 2, half = i & 1;
                    var degree = locators[at + i].Length - 1;
                    var count = (int)results[pair * 20 + half];
                    if (count != degree)
                        continue;
                    var powers = new int[count];
                    for (var k = 0; k < count; k++) powers[k] = (int)results[pair * 20 + 2 + 8 * half + k];
                    found[at + i] = powers;
                }
            }

            return found;
        }

        public void Guess(ReadOnlySpan<uint> sets, Span<uint> results)
        {
            var count = sets.Length / GuessSets.SetSize;
            for (var at = 0; at < count; at += SetsAtOnce)
            {
                var n = Math.Min(SetsAtOnce, count - at);
                var mapped = Map(_input, 4);
                try
                {
                    sets.Slice(at * GuessSets.SetSize, n * GuessSets.SetSize).CopyTo(new Span<uint>(mapped.Data, n * GuessSets.SetSize));
                }
                finally
                {
                    Unmap(_input);
                }

                Run(_guess, _guessedView, (uint)n, (uint)((n * GuessSets.Cells + 63) / 64));
                var size = n * GuessSets.ResultSize;
                Back(_guessed, (uint)size * 4, MemoryMarshal.AsBytes(results.Slice(at * GuessSets.ResultSize, size)));
            }
        }

        public void Dispose()
        {
            foreach (var resource in new[] { _guessedView, _guessed, _guess, _constants, _back, _foundView, _found, _stateView, _state, _inputView, _input, _roots, _syn })
                Release(resource);
            if (_context != null) ((delegate* unmanaged[Stdcall]<void*, void>)Method(_context, 111))(_context);
            Release(_context);
            Release(_device);
            _guessedView = _guessed = _guess = _constants = _back = _foundView = _found = _stateView = _state = _inputView = _input = _roots = _syn = _context = _device = null;
        }
    }
}
