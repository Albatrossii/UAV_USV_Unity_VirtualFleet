mergeInto(LibraryManager.library, {
  VueFleetCameraInset: function () {
    try {
      var frame = window.frameElement;
      if (!frame) return 0;
      var chart = frame.ownerDocument.querySelector('.intent-telemetry:not(.docked):not(.collapsed)');
      if (!chart) return 0;
      var view = frame.getBoundingClientRect();
      var box = chart.getBoundingClientRect();
      if (!view.width || !box.width || !box.height || box.right <= view.left ||
          box.left >= view.right || box.bottom <= view.top || box.top >= view.bottom) return 0;
      // Positive margins are on the left. Allow for the outer label gutter.
      return box.left + box.right <= view.left + view.right
        ? (box.right - view.left + 16) / view.width
        : -(view.right - box.left + 16) / view.width;
    } catch (error) {
      return 0;
    }
  },
  VueWebGlPostMessage: function (messagePointer) {
    var message = UTF8ToString(messagePointer);
    setTimeout(function () {
      if (typeof window.receiveUnityMessage === 'function') {
        window.receiveUnityMessage(message);
      }
    }, 0);
  },
});
