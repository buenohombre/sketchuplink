require_relative 'base'

module SketchupLink
  module Commands
    class OpenSession < Base
      def execute(request)
        require_keys(request, %w[command])
        SketchupLink.create_session
      end
    end
  end
end
