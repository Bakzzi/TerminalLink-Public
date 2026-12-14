namespace TerminalLink.Requests;

// Fixed codes only: never persist or display arbitrary terminal/exception content.
internal static class RequestFailure {
 static readonly (string code,string message)[] known=[
  ("remote-timeout","원격 요청 확인 시간이 초과되었습니다."),
  ("remote-change","원격 알림의 대화 또는 터미널이 바뀌었습니다."),
  ("remote-source","원격 요청의 대화가 변경되었습니다."),
  ("remote-record","원격 알림의 원본이 바뀌었습니다."),
  ("record-unavailable","알림의 대화 기록을 확인하지 못했습니다. 앱에서 다시 연결하세요."),
  ("request-binding-unavailable","이 질문과 터미널의 연결을 확인하지 못했습니다. 답변은 유지됩니다."),
  ("request-owner-unavailable","이 대화의 기록을 작성 중인 Codex를 확인하지 못했습니다. 답변은 유지됩니다."),
  ("ambiguous-request","같은 질문이 여러 개입니다. 터미널에서 선택하세요."),
  ("request-closed","이미 끝난 요청입니다."),
  ("prompt-unavailable","요청이 이미 끝났거나 화면이 바뀌었습니다. 앱에서 확인하세요."),
  ("question-changed","다른 질문으로 바뀌었습니다. 새 요청을 확인하세요."),
  ("choices-changed","선택지가 바뀌었습니다. 새 요청을 확인하세요."),
  ("request-draft","PC에서 답변을 작성 중입니다. 앱에서 확인하세요."),
  ("selection-unconfirmed","선택 변경을 확인하지 못했습니다. 앱에서 확인하세요."),
  ("selection-mismatch","선택을 확인하지 못했습니다. 앱에서 확인하세요."),
  ("selection-changed","PC의 선택이 바뀌어 전송하지 않았습니다."),
  ("answer-unconfirmed","요청 답변의 입력을 확인하지 못해 전송하지 않았습니다. 앱에서 확인하세요.")
 ];
 internal static string Code(string message)=>known.FirstOrDefault(x=>x.message==message).code??"RejectedBeforeWrite";
 internal static string Message(string code)=>known.FirstOrDefault(x=>x.code==code).message??"전송하지 못했습니다. 작성한 답변은 유지됩니다. 다시 확인해 주세요.";
}
