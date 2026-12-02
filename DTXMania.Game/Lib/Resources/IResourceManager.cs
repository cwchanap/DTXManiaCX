using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace DTXMania.Game.Lib.Resources
{
    /// <summary>
    /// Core resource management interface for DTXManiaCX
    /// Provides centralized loading, caching, and disposal of game resources
    /// Based on DTXMania's CSkin.Path() and resource management patterns
    /// </summary>
    public interface IResourceManager : IDisposable
    {
        #region Resource Loading

        /// <summary>
        /// Load a texture from the specified path
        /// Uses skin path resolution and caching
        /// </summary>
        /// <param name="path">Relative path to texture file</param>
        /// <returns>Texture interface with reference counting</returns>
        ITexture LoadTexture(string path);

        /// <summary>
        /// Load a texture with specific parameters
        /// </summary>
        /// <param name="path">Relative path to texture file</param>
        /// <param name="enableTransparency">Enable black color key transparency</param>
        /// <returns>Texture interface with reference counting</returns>
        ITexture LoadTexture(string path, bool enableTransparency);

        /// <summary>
        /// Load a texture and report whether it really came from the file.
        /// <see cref="LoadTexture"/> always returns a texture — a 1x1 fallback
        /// on failure — so callers that must distinguish a failed decode from
        /// a valid image use this variant. On failure <paramref name="texture"/>
        /// receives the fallback (still caller-owned) and the method returns
        /// false; the caller decides whether to release it.
        /// </summary>
        /// <param name="path">Path to texture file</param>
        /// <param name="texture">The loaded (or fallback) texture</param>
        /// <returns>True when the texture loaded successfully</returns>
        bool TryLoadTexture(string path, out ITexture texture);

        /// <summary>
        /// Load a sound and report whether it really came from the file —
        /// the sound twin of <see cref="TryLoadTexture"/>. On failure
        /// <paramref name="sound"/> receives the silent fallback sound
        /// (still caller-owned); it is null only when even that fallback
        /// could not be created.
        /// </summary>
        /// <param name="path">Path to sound file</param>
        /// <param name="sound">The loaded (or fallback) sound, or null when even the fallback fails</param>
        /// <returns>True when the sound loaded successfully</returns>
        bool TryLoadSound(string path, [NotNullWhen(true)] out ISound? sound);

        /// <summary>
        /// Load a font from the specified path
        /// Supports both system fonts and private font files
        /// </summary>
        /// <param name="path">Path to font file or system font name</param>
        /// <param name="size">Font size in pixels</param>
        /// <returns>Font interface with rendering capabilities, or null only when even the fallback font could not be created</returns>
        IFont? LoadFont(string path, int size);

        /// <summary>
        /// Load a font with specific style
        /// </summary>
        /// <param name="path">Path to font file or system font name</param>
        /// <param name="size">Font size in pixels</param>
        /// <param name="style">Font style (Bold, Italic, etc.)</param>
        /// <returns>Font interface with rendering capabilities, or null only when even the fallback font could not be created</returns>
        IFont? LoadFont(string path, int size, FontStyle style);

        /// <summary>
        /// Load a sound from the specified path
        /// Supports common audio formats (WAV, OGG, etc.)
        /// </summary>
        /// <param name="path">Relative path to sound file</param>
        /// <returns>Sound interface with playback capabilities, or null only when even the silent fallback could not be created</returns>
        ISound? LoadSound(string path);

        /// <summary>
        /// Creates a new 1x1 texture of the specified color.
        /// This texture is managed and cached by the resource manager.
        /// </summary>
        /// <param name="color">The color of the texture.</param>
        /// <returns>A managed texture instance.</returns>
        ITexture CreateTextureFromColor(Color color);

        #endregion

        #region Path Management

        /// <summary>
        /// Set the current skin path for resource resolution
        /// Based on DTXMania's skin switching system
        /// </summary>
        /// <param name="skinPath">Path to skin directory</param>
        void SetSkinPath(string skinPath);

        /// <summary>
        /// Resolve a relative path to absolute path using current skin
        /// Implements DTXMania's CSkin.Path() pattern
        /// </summary>
        /// <param name="relativePath">Relative path from skin root</param>
        /// <returns>Absolute path to resource</returns>
        string ResolvePath(string relativePath);

        /// <summary>
        /// Check if a resource exists at the specified path
        /// </summary>
        /// <param name="relativePath">Relative path to check</param>
        /// <returns>True if resource exists</returns>
        bool ResourceExists(string relativePath);

        /// <summary>
        /// Set box.def skin path for temporary skin override
        /// Based on DTXMania's box.def skin system
        /// </summary>
        /// <param name="boxDefSkinPath">Path to box.def skin directory</param>
        void SetBoxDefSkinPath(string boxDefSkinPath);

        /// <summary>
        /// Enable or disable box.def skin usage
        /// </summary>
        /// <param name="useBoxDefSkin">True to use box.def skins when available</param>
        void SetUseBoxDefSkin(bool useBoxDefSkin);

        /// <summary>
        /// Get current effective skin path (considering box.def override)
        /// </summary>
        /// <returns>Current skin path being used</returns>
        string GetCurrentEffectiveSkinPath();

        /// <summary>
        /// Theme values for the effective skin (Theme.ini at the skin root).
        /// Never null; returns an empty theme when the skin has no theme file.
        /// Reloaded automatically when the skin path changes.
        /// </summary>
        /// <remarks>
        /// Consumed by stage renderers and song-list components for theme-driven
        /// typography, color, and layout overrides. Current consumers include
        /// StartupStage, ConfigStage, SongSelectionStage, SongTransitionStage,
        /// PerformanceStage, ResultStage / ResultScreenRenderer, and the
        /// PlayHistoryPanel / SongStatusPanel / SongListDisplay components. The
        /// implementation lazily loads Theme.ini for the effective skin and
        /// invalidates the cache when the skin path, box.def path, or box.def
        /// usage changes (see ResourceManager.SetSkinPath / SetBoxDefSkinPath /
        /// SetUseBoxDefSkin).
        /// </remarks>
        ISkinTheme CurrentTheme { get; }

        #endregion

        #region Resource Management

        /// <summary>
        /// Unload all cached resources
        /// Implements DTXMania's disposal patterns
        /// </summary>
        void UnloadAll();

        /// <summary>
        /// Unload resources matching the specified pattern
        /// </summary>
        /// <param name="pathPattern">Path pattern to match</param>
        void UnloadByPattern(string pathPattern);

        /// <summary>
        /// Get current resource usage statistics
        /// </summary>
        /// <returns>Resource usage information</returns>
        ResourceUsageInfo GetUsageInfo();

        /// <summary>
        /// Force garbage collection of unused resources
        /// </summary>
        void CollectUnusedResources();

        #endregion

        #region Events

        /// <summary>
        /// Raised when a resource fails to load
        /// </summary>
        event EventHandler<ResourceLoadFailedEventArgs>? ResourceLoadFailed;

        /// <summary>
        /// Raised when skin path changes
        /// </summary>
        event EventHandler<SkinChangedEventArgs>? SkinChanged;

        #endregion
    }

    /// <summary>
    /// Font style enumeration
    /// </summary>
    public enum FontStyle
    {
        Regular = 0,
        Bold = 1,
        Italic = 2,
        Underline = 4,
        Strikeout = 8
    }

    /// <summary>
    /// Resource usage statistics
    /// </summary>
    public class ResourceUsageInfo
    {
        public int LoadedTextures { get; set; }
        public int LoadedFonts { get; set; }
        public int LoadedSounds { get; set; }
        public long TotalMemoryUsage { get; set; }
        public int CacheHits { get; set; }
        public int CacheMisses { get; set; }
        public TimeSpan TotalLoadTime { get; set; }
    }

    /// <summary>
    /// Event args for resource load failures
    /// </summary>
    public class ResourceLoadFailedEventArgs : EventArgs
    {
        public string Path { get; }
        public Exception? Exception { get; }
        public string? ErrorMessage { get; }

        public ResourceLoadFailedEventArgs(string path, Exception? exception, string? errorMessage = null)
        {
            Path = path;
            Exception = exception;
            ErrorMessage = errorMessage ?? exception?.Message;
        }
    }

    /// <summary>
    /// Event args for skin changes
    /// </summary>
    public class SkinChangedEventArgs : EventArgs
    {
        public string OldSkinPath { get; }
        public string NewSkinPath { get; }

        public SkinChangedEventArgs(string oldSkinPath, string newSkinPath)
        {
            OldSkinPath = oldSkinPath;
            NewSkinPath = newSkinPath;
        }
    }
}
