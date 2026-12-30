using System;
using System.Collections.Generic;
using System.Text;

namespace AirPlayServer;

// Makes QR codes (ISO/IEC 18004) for short links: byte mode, error correction
// level M, versions 1 to 6, which hold up to 106 bytes.
internal static class QrCode
{
    public const int MaxBytes = 106;

    // By version, for level M.
    private static readonly int[] TotalCodewords = [26, 44, 70, 100, 134, 172];
    private static readonly int[] EccPerBlock = [10, 16, 26, 18, 24, 16];
    private static readonly int[] Blocks = [1, 1, 1, 2, 2, 4];

    // [row, column], true for dark, without the quiet zone of four modules
    // that has to surround it.
    public static bool[,] Encode(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > MaxBytes)
        {
            throw new ArgumentException("Too long for a QR code", nameof(text));
        }
        int version = 1;
        while (bytes.Length > DataCodewords(version) - 2)
        {
            version++;
        }

        byte[] codewords = AddErrorCorrection(CreateData(bytes, DataCodewords(version)), version);
        int size = 17 + 4 * version;
        bool[,] best = new bool[size, size];
        int bestPenalty = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            bool[,] modules = new bool[size, size];
            bool[,] reserved = new bool[size, size];
            DrawPatterns(modules, reserved, version);
            DrawFormat(modules, reserved, mask);
            DrawData(modules, reserved, codewords, mask);
            int penalty = Penalty(modules);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                best = modules;
            }
        }
        return best;
    }

    private static int DataCodewords(int version) =>
        TotalCodewords[version - 1] - EccPerBlock[version - 1] * Blocks[version - 1];

    private static byte[] CreateData(byte[] bytes, int capacity)
    {
        // Mode 0100, an 8-bit length, the bytes and a terminator of 0000 fill
        // whole codewords.
        byte[] data = new byte[capacity];
        data[0] = (byte)(0x40 | bytes.Length >> 4);
        data[1] = (byte)(bytes.Length << 4);
        for (int i = 0; i < bytes.Length; i++)
        {
            data[i + 1] |= (byte)(bytes[i] >> 4);
            data[i + 2] = (byte)(bytes[i] << 4);
        }
        for (int i = bytes.Length + 2, pad = 0; i < capacity; i++, pad++)
        {
            data[i] = (byte)(pad % 2 == 0 ? 0xEC : 0x11);
        }
        return data;
    }

    // Also used by the tests.
    internal static byte[] AddErrorCorrection(byte[] data, int version)
    {
        // All blocks are the same size in these versions.
        int blocks = Blocks[version - 1];
        int dataLength = data.Length / blocks;
        int eccLength = EccPerBlock[version - 1];
        byte[] generator = CreateGenerator(eccLength);
        byte[] result = new byte[data.Length + eccLength * blocks];
        for (int block = 0; block < blocks; block++)
        {
            ReadOnlySpan<byte> part = data.AsSpan(block * dataLength, dataLength);
            byte[] ecc = Remainder(part, generator);
            for (int i = 0; i < dataLength; i++)
            {
                result[i * blocks + block] = part[i];
            }
            for (int i = 0; i < eccLength; i++)
            {
                result[data.Length + i * blocks + block] = ecc[i];
            }
        }
        return result;
    }

    // (x - 2^0)(x - 2^1)... without the leading 1, highest power first.
    private static byte[] CreateGenerator(int degree)
    {
        byte[] result = new byte[degree];
        result[degree - 1] = 1;
        byte root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                result[j] = Multiply(result[j], root);
                if (j + 1 < degree)
                {
                    result[j] ^= result[j + 1];
                }
            }
            root = Multiply(root, 2);
        }
        return result;
    }

    private static byte[] Remainder(ReadOnlySpan<byte> data, byte[] generator)
    {
        byte[] result = new byte[generator.Length];
        foreach (byte value in data)
        {
            byte factor = (byte)(value ^ result[0]);
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (int i = 0; i < result.Length; i++)
            {
                result[i] ^= Multiply(generator[i], factor);
            }
        }
        return result;
    }

    // In GF(2^8) modulo x^8 + x^4 + x^3 + x^2 + 1.
    private static byte Multiply(byte a, byte b)
    {
        int result = 0;
        for (int bit = 7; bit >= 0; bit--)
        {
            result = (result << 1) ^ ((result >> 7) * 0x11D);
            result ^= ((b >> bit) & 1) * a;
        }
        return (byte)result;
    }

    private static void DrawPatterns(bool[,] modules, bool[,] reserved, int version)
    {
        int size = modules.GetLength(0);
        void Set(int row, int column, bool dark)
        {
            if (row >= 0 && row < size && column >= 0 && column < size)
            {
                modules[row, column] = dark;
                reserved[row, column] = true;
            }
        }

        for (int i = 0; i < size; i++)
        {
            Set(6, i, i % 2 == 0);
            Set(i, 6, i % 2 == 0);
        }
        // Finders with their light border.
        foreach ((int row, int column) in new[] { (3, 3), (3, size - 4), (size - 4, 3) })
        {
            for (int y = -4; y <= 4; y++)
            {
                for (int x = -4; x <= 4; x++)
                {
                    int distance = Math.Max(Math.Abs(x), Math.Abs(y));
                    Set(row + y, column + x, distance != 2 && distance != 4);
                }
            }
        }
        if (version >= 2)
        {
            int center = size - 7;
            for (int y = -2; y <= 2; y++)
            {
                for (int x = -2; x <= 2; x++)
                {
                    Set(center + y, center + x, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
                }
            }
        }
    }

    private static void DrawFormat(bool[,] modules, bool[,] reserved, int mask)
    {
        // Level M is 00, followed by the mask and a BCH code.
        int remainder = mask;
        for (int i = 0; i < 10; i++)
        {
            remainder = (remainder << 1) ^ ((remainder >> 9) * 0x537);
        }
        int bits = (mask << 10 | remainder) ^ 0x5412;

        int size = modules.GetLength(0);
        void Set(int row, int column, int bit)
        {
            modules[row, column] = (bits >> bit & 1) != 0;
            reserved[row, column] = true;
        }
        for (int i = 0; i < 6; i++)
        {
            Set(i, 8, i);
            Set(8, i, 14 - i);
        }
        Set(7, 8, 6);
        Set(8, 8, 7);
        Set(8, 7, 8);
        for (int i = 0; i < 8; i++)
        {
            Set(8, size - 1 - i, i);
        }
        for (int i = 8; i < 15; i++)
        {
            Set(size - 15 + i, 8, i);
        }
        // Always dark.
        modules[size - 8, 8] = true;
        reserved[size - 8, 8] = true;
    }

    // Up and down in columns two wide, from the bottom right.
    private static void DrawData(bool[,] modules, bool[,] reserved, byte[] codewords, int mask)
    {
        int size = modules.GetLength(0);
        int bit = 0;
        bool up = true;
        for (int right = size - 1; right > 0; right -= 2)
        {
            if (right == 6)
            {
                right--;
            }
            for (int i = 0; i < size; i++)
            {
                int row = up ? size - 1 - i : i;
                for (int column = right; column > right - 2; column--)
                {
                    if (reserved[row, column])
                    {
                        continue;
                    }
                    // A few modules at the end stay without data.
                    bool dark = bit < codewords.Length * 8 && (codewords[bit / 8] >> (7 - bit % 8) & 1) != 0;
                    bit++;
                    modules[row, column] = dark ^ IsMasked(mask, row, column);
                }
            }
            up = !up;
        }
    }

    private static bool IsMasked(int mask, int row, int column) => mask switch
    {
        0 => (row + column) % 2 == 0,
        1 => row % 2 == 0,
        2 => column % 3 == 0,
        3 => (row + column) % 3 == 0,
        4 => (row / 2 + column / 3) % 2 == 0,
        5 => row * column % 2 + row * column % 3 == 0,
        6 => (row * column % 2 + row * column % 3) % 2 == 0,
        _ => ((row + column) % 2 + row * column % 3) % 2 == 0,
    };

    // The mask with the lowest penalty is the easiest to read.
    private static int Penalty(bool[,] modules)
    {
        int size = modules.GetLength(0);
        int penalty = 0;
        int dark = 0;
        bool[] line = new bool[size];
        for (int i = 0; i < size * 2; i++)
        {
            for (int j = 0; j < size; j++)
            {
                line[j] = i < size ? modules[i, j] : modules[j, i - size];
            }
            for (int j = 0, run = 0; j < size; j++)
            {
                run = j > 0 && line[j] == line[j - 1] ? run + 1 : 1;
                penalty += run == 5 ? 3 : run > 5 ? 1 : 0;
                penalty += LooksLikeFinder(line, j) ? 40 : 0;
            }
        }
        for (int row = 0; row < size; row++)
        {
            for (int column = 0; column < size; column++)
            {
                bool value = modules[row, column];
                dark += value ? 1 : 0;
                if (row > 0 && column > 0 && value == modules[row - 1, column] &&
                    value == modules[row, column - 1] && value == modules[row - 1, column - 1])
                {
                    penalty += 3;
                }
            }
        }
        return penalty + Math.Abs(dark * 20 - size * size * 10) / (size * size) * 10;
    }

    // 1011101 with four light modules on one side.
    private static bool LooksLikeFinder(ReadOnlySpan<bool> line, int start)
    {
        const int Pattern = 0b1011101;
        if (start + 11 > line.Length)
        {
            return false;
        }
        int bits = 0;
        foreach (bool dark in line.Slice(start, 11))
        {
            bits = bits << 1 | (dark ? 1 : 0);
        }
        return bits is Pattern << 4 or Pattern;
    }
}
