(function () {
  "use strict";

  var sendButton = document.getElementById("sendBtn");
  var cancelButton = document.getElementById("cancelRequestBtn");
  var requestInput = document.getElementById(sendButton.dataset.requestInput);
  var responseStates = document.querySelectorAll("[data-request-response]");
  var responseTabs = document.querySelector(".resp-tabs");
  var responseSearch = document.querySelector(".resp-search");
  var sendLabel = sendButton.innerHTML;
  var requestTimer;

  function showResponse(state) {
    responseStates.forEach(function (element) {
      element.hidden = element.dataset.requestResponse !== state;
    });
    responseTabs.hidden = state !== "success";
    if (responseSearch) responseSearch.hidden = state !== "success";
    sendButton.disabled = state === "loading";
    sendButton.innerHTML = sendButton.disabled ? "发送中…" : sendLabel;
  }

  sendButton.addEventListener("click", function () {
    if (!requestInput.value.trim()) {
      protoToast(sendButton.dataset.emptyMessage);
      requestInput.focus();
      return;
    }

    // 发送过程和结果只由本地定时器模拟。
    responseTabs.querySelector('[data-v="Body"]').click();
    showResponse("loading");
    requestTimer = setTimeout(function () {
      showResponse("success");
      protoToast("HTTP 200 · " + sendButton.dataset.responseDuration + "（演示响应）");
    }, 2500);
  });

  cancelButton.addEventListener("click", function () {
    clearTimeout(requestTimer);
    showResponse("cancelled");
    sendButton.focus();
  });

  showResponse("idle");
})();
