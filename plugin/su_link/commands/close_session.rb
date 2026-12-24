require_relative 'base'

module SketchupLink
  module Commands
    class CloseSession < Base
      def execute(request)
        require_keys(request, %w[command session_token])
        authenticate(request)
        SketchupLink.close_session(request['session_token'])
      end
    end
  end
end
