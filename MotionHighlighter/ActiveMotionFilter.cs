using OpenCvSharp;

namespace MotionHighlighter
{
    /// <summary>
    /// Filters background-subtraction foreground masks so green bounding boxes track only actively
    /// moving objects rather than lingering red background-adaptation trails or vacated ghosts.
    /// </summary>
    public static class ActiveMotionFilter
    {
        /// <summary>
        /// Builds a binary mask containing only actively moving foreground regions by combining
        /// noise-suppressed 3-frame differencing with background-departure rejection.
        /// </summary>
        /// <param name="binaryForegroundMask">Thresholded foreground mask derived from the running-average background model.</param>
        /// <param name="currentFrameGray">Current frame in 8-bit single-channel grayscale.</param>
        /// <param name="previousFrameGray">Previous frame in 8-bit single-channel grayscale, or null if unavailable.</param>
        /// <param name="prevPrevFrameGray">Frame from two steps ago in 8-bit single-channel grayscale, or null if unavailable.</param>
        /// <param name="backgroundGray">Current 8-bit grayscale background model used to distinguish arriving objects from vacated trails.</param>
        /// <param name="motionThreshold">User-configured motion threshold (1-255).</param>
        /// <param name="filterTrails">When true, restricts the mask to actively moving pixels; when false, returns a copy of the foreground mask.</param>
        /// <returns>A newly allocated 8-bit binary mask suitable for contour extraction and bounding box tracking.</returns>
        public static Mat BuildActiveMotionMask(
            Mat binaryForegroundMask,
            Mat currentFrameGray,
            Mat? previousFrameGray,
            Mat? prevPrevFrameGray,
            Mat? backgroundGray,
            int motionThreshold,
            bool filterTrails)
        {
            if (binaryForegroundMask == null || binaryForegroundMask.Empty())
            {
                return new Mat();
            }

            if (!filterTrails
                || currentFrameGray == null
                || currentFrameGray.Empty()
                || previousFrameGray == null
                || previousFrameGray.Empty()
                || previousFrameGray.Size() != currentFrameGray.Size())
            {
                return binaryForegroundMask.Clone();
            }

            // Suppress single-pixel sensor and codec noise before frame differencing so
            // compression flicker over static red trails does not trigger false active motion.
            OpenCvSharp.Size blurSize = new OpenCvSharp.Size(5, 5);
            using Mat currBlur = new Mat();
            using Mat prevBlur = new Mat();
            Cv2.GaussianBlur(currentFrameGray, currBlur, blurSize, 0);
            Cv2.GaussianBlur(previousFrameGray, prevBlur, blurSize, 0);

            int activeThreshold = Math.Max(10, (int)Math.Round(motionThreshold * 0.6));

            using Mat diff1 = new Mat();
            Cv2.Absdiff(currBlur, prevBlur, diff1);

            using Mat activeMask = new Mat();
            Cv2.Threshold(diff1, activeMask, activeThreshold, 255, ThresholdTypes.Binary);

            // 3-frame differencing: intersecting |I_t - I_{t-1}| with |I_t - I_{t-2}| eliminates
            // the vacated silhouette from frame t-1 while preserving the current moving subject.
            if (prevPrevFrameGray != null
                && !prevPrevFrameGray.Empty()
                && prevPrevFrameGray.Size() == currentFrameGray.Size())
            {
                using Mat prevPrevBlur = new Mat();
                Cv2.GaussianBlur(prevPrevFrameGray, prevPrevBlur, blurSize, 0);

                using Mat diff2 = new Mat();
                Cv2.Absdiff(currBlur, prevPrevBlur, diff2);

                using Mat mask2 = new Mat();
                Cv2.Threshold(diff2, mask2, activeThreshold, 255, ThresholdTypes.Binary);

                Cv2.BitwiseAnd(activeMask, mask2, activeMask);
            }

            // Reject pixels that just returned to the background (vacated trailing edge) where the
            // current frame is significantly closer to the background model than the previous frame was.
            if (backgroundGray != null
                && !backgroundGray.Empty()
                && backgroundGray.Size() == currentFrameGray.Size())
            {
                using Mat bgBlur = new Mat();
                Cv2.GaussianBlur(backgroundGray, bgBlur, blurSize, 0);

                using Mat currBgDiff = new Mat();
                using Mat prevBgDiff = new Mat();
                Cv2.Absdiff(currBlur, bgBlur, currBgDiff);
                Cv2.Absdiff(prevBlur, bgBlur, prevBgDiff);

                using Mat halfPrevBgDiff = new Mat();
                Cv2.ConvertScaleAbs(prevBgDiff, halfPrevBgDiff, 0.5, 0);

                // excessPrev > 0 wherever currBgDiff < halfPrevBgDiff (pixel returned toward background).
                // BinaryInv yields 255 where currBgDiff >= halfPrevBgDiff and 0 where it dropped toward background.
                using Mat excessPrev = new Mat();
                Cv2.Subtract(halfPrevBgDiff, currBgDiff, excessPrev);

                using Mat arrivingMask = new Mat();
                Cv2.Threshold(excessPrev, arrivingMask, 0, 255, ThresholdTypes.BinaryInv);

                Cv2.BitwiseAnd(activeMask, arrivingMask, activeMask);
            }

            // Remove tiny isolated speckles before dilating so noise never expands into large blocks.
            using Mat openKernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new OpenCvSharp.Size(3, 3));
            using Mat cleanedActive = new Mat();
            Cv2.MorphologyEx(activeMask, cleanedActive, MorphTypes.Open, openKernel);

            // Dilate moderately to bridge internal edges of moving subjects without bleeding back into red trails.
            using Mat dilateKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new OpenCvSharp.Size(9, 9));
            using Mat dilatedActive = new Mat();
            Cv2.Dilate(cleanedActive, dilatedActive, dilateKernel);

            Mat result = new Mat();
            Cv2.BitwiseAnd(binaryForegroundMask, dilatedActive, result);
            return result;
        }
    }
}
