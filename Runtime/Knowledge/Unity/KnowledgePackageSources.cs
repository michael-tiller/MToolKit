using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.AssetLoader.Interfaces;
using UnityEngine;

namespace MToolKit.Knowledge.Unity
{
    public interface IKnowledgePackageSource
    {
        UniTask<string> LoadAsync(CancellationToken cancellationToken = default);
    }

    public sealed class TextAssetKnowledgePackageSource : IKnowledgePackageSource
    {
        private readonly TextAsset asset;

        public TextAssetKnowledgePackageSource(TextAsset asset)
        {
            this.asset = asset != null ? asset : throw new ArgumentNullException(nameof(asset));
        }

        public UniTask<string> LoadAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return UniTask.FromResult(asset.text);
        }
    }

    public sealed class AddressableKnowledgePackageSource : IKnowledgePackageSource
    {
        private readonly IAssetLoader loader;
        private readonly string key;

        public AddressableKnowledgePackageSource(IAssetLoader loader, string key)
        {
            this.loader = loader ?? throw new ArgumentNullException(nameof(loader));
            this.key = !string.IsNullOrWhiteSpace(key) ? key : throw new ArgumentException("Package address is required.", nameof(key));
        }

        public async UniTask<string> LoadAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Acquire and release the asset as one operation even if the owning plugin shuts down while it loads.
            var asset = await loader.LoadAsync<TextAsset>(key);
            if (asset == null)
                throw new InvalidOperationException($"Knowledge package '{key}' could not be loaded.");
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                return asset.text;
            }
            finally
            {
                loader.Release(asset);
            }
        }
    }
}
