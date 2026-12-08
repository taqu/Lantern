using System.Buffers.Binary;
using OpenMcdf;

namespace Lantern.Infrastructure.Extraction;

/// <summary>
/// Resolves the presentation order of slides in a legacy PowerPoint (.ppt) file ([MS-PPT] 2.1.2):
/// Current User stream → newest UserEditAtom → chain of PersistDirectoryAtoms (persist id → stream
/// offset) → DocumentContainer → slide SlideListWithText, whose SlidePersistAtoms list the slides in
/// presentation order. The result maps the stream offset of each SlideContainer to its one-based
/// slide number. Slide containers are not stored in presentation order (slides moved in
/// PowerPoint keep their stream position, and incremental saves append new versions), so record
/// order alone cannot be trusted. Returns null when any structure is missing or inconsistent.
/// </summary>
internal static class PptSlideOrder
{
    private const ushort RtCurrentUserAtom = 0x0FF6;
    private const ushort RtUserEditAtom = 0x0FF5;
    private const ushort RtPersistDirectoryAtom = 0x1772;
    private const ushort RtDocument = 0x03E8;
    private const ushort RtSlideListWithText = 0x0FF0;
    private const ushort RtSlidePersistAtom = 0x03F3;
    private const ushort RtSlide = 0x03EE;
    private const int MaxEdits = 1_000;
    private const int MaxPersistEntries = 1_000_000;
    private const int MaxSlides = 100_000;

    public static IReadOnlyDictionary<int, int>? Read(RootStorage storage, byte[] data)
    {
        try
        {
            byte[]? currentUser = ReadStream(storage, "Current User");
            if (currentUser == null || currentUser.Length < 20) return null;
            if (BinaryPrimitives.ReadUInt16LittleEndian(currentUser.AsSpan(2, 2)) != RtCurrentUserAtom) return null;
            uint editOffset = BinaryPrimitives.ReadUInt32LittleEndian(currentUser.AsSpan(16, 4));

            // Walk the edit chain from newest to oldest, remembering each persist directory.
            List<uint> directories = [];
            uint? docPersistId = null;
            HashSet<uint> visited = [];
            while (editOffset != 0 || directories.Count == 0)
            {
                if (!visited.Add(editOffset) || visited.Count > MaxEdits) return null;
                if (!TryHeader(data, editOffset, out ushort type, out int bodyStart, out int bodyLength) || type != RtUserEditAtom || bodyLength < 20) return null;
                docPersistId ??= BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(bodyStart + 16, 4));
                directories.Add(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(bodyStart + 12, 4)));
                editOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(bodyStart + 8, 4));
                if (editOffset == 0) break;
            }

            // Apply directories oldest first so newer edits override older offsets.
            Dictionary<uint, int> persist = [];
            for (int d = directories.Count - 1; d >= 0; d--)
            {
                if (!TryHeader(data, directories[d], out ushort type, out int start, out int length) || type != RtPersistDirectoryAtom) return null;
                int position = start, end = start + length;
                while (position + 4 <= end)
                {
                    uint entry = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(position, 4));
                    uint persistId = entry & 0xFFFFF;
                    int count = (int)(entry >> 20);
                    position += 4;
                    if (position + count * 4 > end) return null;
                    for (int i = 0; i < count; i++, position += 4)
                    {
                        if (persist.Count > MaxPersistEntries) return null;
                        persist[persistId + (uint)i] = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(position, 4));
                    }
                }
            }

            if (docPersistId is not uint docId || !persist.TryGetValue(docId, out int documentOffset)) return null;
            if (!TryHeader(data, (uint)documentOffset, out ushort docType, out int docStart, out int docLength) || docType != RtDocument) return null;

            // The slide list is the SlideListWithText container with recInstance 0.
            Dictionary<int, int> order = [];
            int cursor = docStart, docEnd = docStart + docLength;
            while (cursor + 8 <= docEnd)
            {
                ushort verInst = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(cursor, 2));
                ushort type = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(cursor + 2, 2));
                long length = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(cursor + 4, 4));
                if (cursor + 8 + length > docEnd) return null;
                if (type == RtSlideListWithText && (verInst >> 4) == 0)
                {
                    int child = cursor + 8, childEnd = cursor + 8 + (int)length;
                    while (child + 8 <= childEnd)
                    {
                        ushort childType = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(child + 2, 2));
                        long childLength = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(child + 4, 4));
                        if (child + 8 + childLength > childEnd) return null;
                        if (childType == RtSlidePersistAtom && childLength >= 4)
                        {
                            uint slidePersistId = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(child + 8, 4));
                            if (!persist.TryGetValue(slidePersistId, out int slideOffset)) return null;
                            if (!TryHeader(data, (uint)slideOffset, out ushort slideType, out _, out _) || slideType != RtSlide) return null;
                            if (order.Count >= MaxSlides) return null;
                            order.TryAdd(slideOffset, order.Count + 1);
                        }
                        child += 8 + (int)childLength;
                    }
                    break;
                }
                cursor += 8 + (int)length;
            }
            return order.Count > 0 ? order : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool TryHeader(byte[] data, uint offset, out ushort type, out int bodyStart, out int bodyLength)
    {
        type = 0; bodyStart = 0; bodyLength = 0;
        if (offset > int.MaxValue - 8 || offset + 8 > data.Length) return false;
        int o = (int)offset;
        type = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(o + 2, 2));
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(o + 4, 4));
        if (length > data.Length - o - 8) return false;
        bodyStart = o + 8;
        bodyLength = (int)length;
        return true;
    }

    private static byte[]? ReadStream(RootStorage storage, string name)
    {
        try
        {
            using CfbStream stream = storage.OpenStream(name);
            if (stream.Length > 64 * 1024) return null;
            byte[] buffer = new byte[stream.Length];
            stream.ReadExactly(buffer);
            return buffer;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
