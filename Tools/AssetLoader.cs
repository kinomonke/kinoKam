using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace kinoKam.Tools;

static class AssetLoader
{
    private const string resourceName = "kinoKam.Content.kinokam";

    private static readonly Dictionary<string, Object> loadedAssets = [];

    private static AssetBundle bundle;
    private static Stream bundleStream;

    public static T LoadAsset<T>(string assetName) where T : Object
    {
        if (loadedAssets.TryGetValue(assetName, out Object cached))
            return cached as T;

        bundle ??= LoadBundle();

        T asset = bundle.LoadAsset<T>(assetName);
        if (asset != null) loadedAssets[assetName] = asset;

        return asset;
    }

    private static AssetBundle LoadBundle()
    {
        Stream stream = typeof(AssetLoader).Assembly
            .GetManifestResourceStream(resourceName) ?? throw new FileNotFoundException(
                $"[{Constants.NAME}]: Embedded asset bundle not found.");

        AssetBundle loaded = AssetBundle.LoadFromStream(stream);
        if (loaded == null)
        {
            stream.Dispose();
            throw new IOException(
                $"[{Constants.NAME}]: Failed to load AssetBundle from stream.");
        }

        bundleStream = stream;
        return loaded;
    }
}