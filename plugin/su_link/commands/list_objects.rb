require_relative 'base'

module SketchupLink
  module Commands
    class ListObjects < Base
      def execute(request)
        require_keys(request, %i[command session_token])
        authenticate(request)
        response('list_objects', objects: SketchupLink.object_registry.list)
      end
    end
  end
end
